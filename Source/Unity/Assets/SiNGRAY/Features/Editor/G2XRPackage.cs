using System.Collections.Generic;
using UnityEditor;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;

namespace Singray.NativeXR.Editor
{
    // Register the existing native loader with Unity XR Management for Android only.
    public sealed class G2XRPackage : IXRPackage, IXRPackageMetadata, IXRLoaderMetadata
    {
        public IXRPackageMetadata metadata => this;
        public string packageId => "com.singray.g2.installer";
        public string packageName => "SiNGRAY G2 SDK Installer";
        public string settingsType => typeof(G2ProjectProfile).FullName;
        public string loaderType => typeof(G2NativeXRLoader).FullName;
        public string loaderName => "SiNGRAY G2 Native XR";
        public List<BuildTargetGroup> supportedBuildTargets { get; } = new List<BuildTargetGroup> { BuildTargetGroup.Android };
        public List<IXRLoaderMetadata> loaderMetadata { get; }

        public G2XRPackage() => loaderMetadata = new List<IXRLoaderMetadata> { this };
        public bool PopulateNewSettingsInstance(ScriptableObject obj) => obj is G2ProjectProfile;
    }
}
