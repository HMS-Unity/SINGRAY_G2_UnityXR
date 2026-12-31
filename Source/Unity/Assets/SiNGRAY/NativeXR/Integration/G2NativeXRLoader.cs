using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Management;
using UnityEngine.Scripting;

namespace Singray.NativeXR
{
    /// <summary>Unity XR Management entry point for G2 input and optional calibrated display.</summary>
    [Preserve]
    public sealed class G2NativeXRLoader : XRLoaderHelper
    {
        public const string InputId = "Singray-G2-Input";
        public const string DisplayId = "Singray-G2-Display";
        private readonly List<XRHandSubsystem> hands = new List<XRHandSubsystem>();

        public override bool Initialize()
        {
            CreateSubsystem<XRInputSubsystemDescriptor, XRInputSubsystem>(
                new List<XRInputSubsystemDescriptor>(), InputId);
            if (GetLoadedSubsystem<XRInputSubsystem>() != null) return true;
            Debug.LogError("[G2-XR-DEVICES] Cannot create the G2 input subsystem. Check the platform plugin and restart the Editor after importing it.");
            return false;
        }

        public override bool Start()
        {
            StartSubsystem<XRInputSubsystem>();
            return GetLoadedSubsystem<XRInputSubsystem>()?.running == true;
        }

        public override bool Stop()
        {
            ReleaseDisplay();
            StopSubsystem<XRInputSubsystem>();
            return true;
        }

        public override bool Deinitialize()
        {
            ReleaseDisplay();
            DestroySubsystem<XRInputSubsystem>();
            hands.Clear();
            return base.Deinitialize();
        }

        internal XRDisplaySubsystem CreateDisplay()
        {
            if (GetLoadedSubsystem<XRDisplaySubsystem>() != null) return null;
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            if (displays.Count != 0) return null;
            CreateSubsystem<XRDisplaySubsystemDescriptor, XRDisplaySubsystem>(
                new List<XRDisplaySubsystemDescriptor>(), DisplayId);
            return GetLoadedSubsystem<XRDisplaySubsystem>();
        }

        internal void ReleaseDisplay()
        {
            var owned = GetLoadedSubsystem<XRDisplaySubsystem>();
            if (owned == null) return;
            if (owned.running) owned.Stop();
            DestroySubsystem<XRDisplaySubsystem>();
        }

        public override T GetLoadedSubsystem<T>()
        {
            if (typeof(T) != typeof(XRHandSubsystem)) return base.GetLoadedSubsystem<T>();
            // XR Hands has its own scene owner and updater. Never start or destroy it here.
            if (base.GetLoadedSubsystem<XRInputSubsystem>() == null) return null;
            SubsystemManager.GetSubsystems(hands);
            foreach (var hand in hands)
                if (hand is G2XRHandSubsystem && hand.running) return hand as T;
            return null;
        }
    }
}
