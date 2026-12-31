using System.Collections.Generic;
using UnityEngine;

namespace Singray.G2
{
    /// <summary>Scene root that records the feature prefab instances placed by the Standard Scene window.</summary>
    [AddComponentMenu(""), DisallowMultipleComponent]
    public sealed class G2StandardScene : MonoBehaviour
    {
        [SerializeField, HideInInspector]
        G2FeatureModule[] modules = new G2FeatureModule[(int)G2Feature.DeviceDiagnostics + 1];

        /// <summary>Prefab instances placed by the window, indexed by G2Feature. Empty slots are null.</summary>
        public IReadOnlyList<G2FeatureModule> PlacedModules => modules;
    }
}
