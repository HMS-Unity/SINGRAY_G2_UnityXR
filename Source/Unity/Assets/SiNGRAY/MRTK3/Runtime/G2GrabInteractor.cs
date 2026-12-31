using MixedReality.Toolkit;
using MixedReality.Toolkit.Input;
using UnityEngine;

namespace Singray.Mrtk3
{
    public sealed class G2GrabInteractor : GrabInteractor, IHandedInteractor
    {
        Handedness IHandedInteractor.Handedness =>
            (xrController as G2HandController)?.Handedness ?? Handedness.None;

        protected override bool TryGetInteractionPoint(out Pose pose)
        {
            if (xrController is G2HandController hand && hand.Tracked)
            {
                pose = hand.PinchPose;
                return true;
            }

            pose = Pose.identity;
            return false;
        }
    }
}
