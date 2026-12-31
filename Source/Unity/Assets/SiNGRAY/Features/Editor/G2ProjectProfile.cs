using System;
using Singray.G2;
using UnityEditor;
using UnityEngine;

namespace Singray.NativeXR.Editor
{
    // The package asset identifies this provider. Customer defaults live outside the installer payload.
    public sealed class G2ProjectProfile : ScriptableObject { }

    [Serializable]
    internal sealed class G2Preferences
    {
        public int mask = 3;
        public bool imu = true, rtsp, automatic, showGeometry = true;
        public G2RgbSize resolution;
        public int page, fisheye, port = G2RtspStream.DefaultPort, fps = 8, quality = 65;
        public bool allowPortFallback = true;
        public float qr = .16f, tag = .16f;
        public G2RtspSource source;
        public string bind = "0.0.0.0";

        internal G2Preferences Copy() => (G2Preferences)MemberwiseClone();
        internal bool Has(G2Feature feature) => (mask & (1 << (int)feature)) != 0;
    }

    [FilePath("ProjectSettings/SiNGRAYG2.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class G2Defaults : ScriptableSingleton<G2Defaults>
    {
        [SerializeField] G2Preferences defaults = new G2Preferences();
        [SerializeField] G2Preferences sampleDefaults;
        [SerializeField] bool savedSamples;

        internal G2Preferences Read(bool samples)
        {
            if (!samples) return defaults.Copy();
            if (savedSamples && sampleDefaults != null) return sampleDefaults.Copy();
            return new G2Preferences { mask = (1 << G2SdkInspector.Labels.Length) - 1, rtsp = true };
        }

        internal void Store(G2Preferences data, bool samples)
        {
            if (samples) { sampleDefaults = data.Copy(); savedSamples = true; }
            else defaults = data.Copy();
            Save(true);
        }
    }

    [CustomEditor(typeof(G2ProjectProfile))]
    internal sealed class G2ProfileInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("Open G2 Settings")) G2StandardSceneWindow.ShowWindow();
        }
    }
}
