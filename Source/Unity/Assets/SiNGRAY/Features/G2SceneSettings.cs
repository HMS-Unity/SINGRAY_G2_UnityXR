using UnityEngine;

namespace Singray.G2
{
    /// <summary>Available controls and startup preferences for a scene that owns interactive sensor panels.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(G2SdkManager))]
    [AddComponentMenu("SiNGRAY/G2 Scene Settings")]
    public sealed class G2SceneSettings : MonoBehaviour
    {
        const int DeviceMask = (1 << (int)G2Feature.Calibration) | (1 << (int)G2Feature.DeviceDiagnostics);
        [SerializeField, HideInInspector] internal int available = ((1 << ((int)G2Feature.PlaneDetection + 1)) - 1) | DeviceMask;
        [SerializeField, HideInInspector] bool deviceOptionsSaved;
        public G2RgbSize rgbSize;
        [Min(.01f)] public float qrWidthMeters = .16f, aprilTagWidthMeters = .16f;
        public bool imu = true;
        public bool rtsp = true;
        [Range(0, 4)] public int startPage;

        public bool Allows(G2Feature feature)
        {
            if (feature == G2Feature.KeyInput || feature == G2Feature.HandTracking)
                return GetComponent<G2SdkManager>().IsConfigured(feature);
            // Older serialized masks contain only the original 15 bits. Never rewrite a scene on load.
            int mask = deviceOptionsSaved ? available : available | DeviceMask;
            return (mask & (1 << (int)feature)) != 0;
        }

        public void SetAvailable(G2Feature feature, bool enabled)
        {
            if (feature == G2Feature.KeyInput || feature == G2Feature.HandTracking)
                GetComponent<G2SdkManager>().SetFeature(feature, enabled);
            int mask = 1 << (int)feature;
            if (!deviceOptionsSaved && (mask & DeviceMask) != 0)
            {
                available |= DeviceMask;
                deviceOptionsSaved = true;
            }
            available = enabled ? available | mask : available & ~mask;
        }
    }
}
