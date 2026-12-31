using MixedReality.Toolkit;
using MixedReality.Toolkit.Input;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace Singray.Mrtk3
{
    public sealed class G2RayInteractor : MRTKRayInteractor, IHandedInteractor
    {
        private MRTKLineVisual lineVisual;

        public bool HasMrtkLineVisual => lineVisual != null;
        internal bool BlockNewSelection { get; set; }

        public override bool CanSelect(IXRSelectInteractable interactable) =>
            (!BlockNewSelection || IsSelecting(interactable)) && base.CanSelect(interactable);

        Handedness IHandedInteractor.Handedness =>
            (xrController as G2HandController)?.Handedness ?? Handedness.None;

        private sealed class G2PoseSource : IPoseSource
        {
            private readonly G2HandController hand;
            private readonly bool aim;

            public G2PoseSource(G2HandController hand, bool aim)
            {
                this.hand = hand;
                this.aim = aim;
            }

            public bool TryGetPose(out Pose pose)
            {
                pose = aim ? hand.AimPose : hand.Palm;
                return hand.Tracked;
            }
        }

        public void UseNativeHand(G2HandController hand)
        {
            AimPoseSource = new G2PoseSource(hand, true);
            DevicePoseSource = new G2PoseSource(hand, false);
            lineVisual = GetComponent<MRTKLineVisual>();
        }

        internal void SetLineVisualEnabled(bool value)
        {
            if (lineVisual != null)
                lineVisual.enabled = value;
        }

        public override void PreprocessInteractor(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            // The rig may enable this ray after MRTKRayInteractor.Update ran for the frame.
            // Set the native pose before XRI samples the newly enabled ray.
            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Dynamic && xrController is G2HandController hand && hand.Tracked)
            {
                Pose aim = hand.AimPose;
                transform.SetPositionAndRotation(aim.position, aim.rotation);
            }
            base.PreprocessInteractor(updatePhase);
        }
    }
}
