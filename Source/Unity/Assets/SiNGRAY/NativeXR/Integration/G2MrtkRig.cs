using System.Collections;
using MixedReality.Toolkit.Input;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace Singray.NativeXR
{
    /// <summary>Activates only the native data provider. MRTK owns the rig and interactions.</summary>
    [DefaultExecutionOrder(-32000), DisallowMultipleComponent]
    [AddComponentMenu("SiNGRAY/Native XR/G2 MRTK Rig")]
    public class G2MrtkRig : MonoBehaviour
    {
        [SerializeField] private XROrigin origin;
        [SerializeField] private G2XRDisplayHost display;
        [SerializeField, Tooltip("Allow MRTK hand meshes on a transparent headset. Leave off to keep the customer prefab settings.")]
        private bool showHandsOnTransparentDisplay;

        public XROrigin Origin => origin;
        public G2XRDisplayHost Display => display;
        protected virtual bool ShowHands => showHandsOnTransparentDisplay;

#if UNITY_EDITOR
        public void Bind(XROrigin rig, G2XRDisplayHost host)
        {
            origin = rig;
            display = host;
        }
#endif

        protected void Awake()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!enabled) return;
            if (!origin || !display || !display.enabled || !display.IsConfigured || display.Origin != origin ||
                !display.TryGetComponent<G2MrtkInputBridge>(out var bridge) || !bridge.UsesOfficialHands ||
                !bridge.enabled || !bridge.IsConfigured ||
                !display.TryGetComponent<G2XRDeviceHost>(out var devices) || !devices.enabled)
            {
                Debug.LogError("[G2-MRTK] Invalid provider. Validate the XR Rig before building.", this);
                enabled = false;
                return;
            }
            display.gameObject.SetActive(true);
#endif
        }

        protected IEnumerator Start()
        {
            // XRI instantiates its models after the rig is enabled.
            if (!ShowHands) yield break;
            var wait = new WaitForSecondsRealtime(0.25f);
            var models = new System.Collections.Generic.List<RiggedHandMeshVisualizer>(2);
            while (origin && display && display.gameObject.activeInHierarchy)
            {
                origin.GetComponentsInChildren(true, models);
                foreach (var model in models) model.ShowHandsOnTransparentDisplays = true;
                if (models.Count >= 2) yield break;
                yield return wait;
            }
        }
    }
}
