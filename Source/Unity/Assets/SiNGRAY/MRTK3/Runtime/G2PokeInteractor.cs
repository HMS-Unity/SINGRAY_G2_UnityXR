using System;
using System.Collections.Generic;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Input;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace Singray.Mrtk3
{
    public sealed class G2PokeInteractor : PokeInteractor, IHandedInteractor
    {
        private Collider[] nearPressTargets = Array.Empty<Collider>();

        Handedness IHandedInteractor.Handedness =>
            (xrController as G2HandController)?.Handedness ?? Handedness.None;

        protected override bool TryGetPokePose(out Pose pose)
        {
            if (xrController is G2HandController hand && hand.Tracked)
            {
                pose = hand.IndexTip;
                return true;
            }

            pose = Pose.identity;
            return false;
        }

        protected override bool TryGetPokeRadius(out float radius)
        {
            radius = 0.006f;
            return true;
        }

        internal void SetNearPressTargets(Collider[] colliders) => nearPressTargets = colliders;

        public override void GetValidTargets(List<IXRInteractable> targets)
        {
            base.GetValidTargets(targets);
            if (!(xrController is G2HandController hand) || !hand.Tracked)
                return;

            // The MRTK sweep misses colliders already overlapping the finger at its start.
            // Keep authored near targets while the endpoint overlaps, using the same trajectory
            // that PressableButton reads to decide press depth and direction.
            Vector3 point = PokeTrajectory.End;
            float radiusSquared = PokeRadius * PokeRadius;
            foreach (var collider in nearPressTargets)
            {
                if (collider == null || !collider.enabled || collider.isTrigger || !collider.gameObject.activeInHierarchy
                    || collider.bounds.SqrDistance(point) > radiusSquared
                    || (collider.ClosestPoint(point) - point).sqrMagnitude > radiusSquared)
                    continue;
                if (interactionManager.TryGetInteractableForCollider(collider, out var target) && !targets.Contains(target))
                    targets.Add(target);
            }
        }
    }
}
