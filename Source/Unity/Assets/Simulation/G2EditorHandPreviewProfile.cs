#if UNITY_EDITOR
using MixedReality.Toolkit;
using MixedReality.Toolkit.Input;
using UnityEngine;

namespace Singray.OfficialMrtk3
{
    [DefaultExecutionOrder(-10000)]
    public sealed class G2EditorHandPreviewProfile : MonoBehaviour
    {
        [SerializeField] private MRTKProfile baseProfile;
        private MRTKProfile previousProfile;
        private MRTKProfile previewProfile;

        private void Awake()
        {
            previousProfile = MRTKProfile.Instance;
            previewProfile = Instantiate(baseProfile);
            previewProfile.LoadedSubsystems.Clear();
            previewProfile.LoadedSubsystems.Add(new SystemType(typeof(SyntheticHandsSubsystem)));
            previewProfile.LoadedSubsystems.Add(new SystemType(typeof(MRTKHandsAggregatorSubsystem)));
            MRTKProfile.Instance = previewProfile;
        }

        private void OnDestroy()
        {
            if (MRTKProfile.Instance == previewProfile)
                MRTKProfile.Instance = previousProfile;
            if (previewProfile != null)
                Destroy(previewProfile);
        }
    }
}
#endif
