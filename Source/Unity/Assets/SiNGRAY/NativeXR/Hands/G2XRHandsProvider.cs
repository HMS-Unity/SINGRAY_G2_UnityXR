using System;
using System.Diagnostics;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.ProviderImplementation;
using Flags = UnityEngine.XR.Hands.XRHandSubsystem.UpdateSuccessFlags;

namespace Singray
{
    public partial class XvXRInput
    {
        // The callback has already converted G2 positions into Unity tracking space.
        // Copy both slots in one critical section. Never retain a native or callback-owned array.
        internal static void CopyXRHands(Pose[] left, Pose[] right, long after, out bool hasLeft, out bool hasRight)
        {
            lock (NativeHandFrameLock)
            {
                long age = Stopwatch.GetTimestamp() - nativeHandArrival;
                bool fresh = nativeHandArrival > after && age >= 0 && age <= Stopwatch.Frequency / 5;
                hasLeft = fresh && CopySlot(0, left);
                hasRight = fresh && CopySlot(1, right);
            }
        }

        private static bool CopySlot(int slot, Pose[] destination)
        {
            var hand = handDatas[slot];
            if (!hand.isTracked || hand.poses == null || hand.poses.Length < PRE_COUNT) return false;
            Array.Copy(hand.poses, destination, PRE_COUNT);
            return true;
        }
    }
}

namespace Singray.NativeXR
{
    /// <summary>Native G2 joint poses in metres, relative to the tracking origin.</summary>
    [Preserve]
    public sealed class G2XRHandsProvider : XRHandSubsystemProvider
    {
        public const string Id = "com.singray.g2.native.xrhands";
        private readonly Pose[] left = new Pose[XvXRInput.PRE_COUNT];
        private readonly Pose[] right = new Pose[XvXRInput.PRE_COUNT];
        private long after;

        // The native callback stores wrist first, then palm. MRTK indexes these in the opposite order.
        // The Unity IDs begin at one. This table is indexed with XRHandJointID.ToIndex().
        private static readonly HandJointID[] NativeJoints =
        {
            HandJointID.Wrist, HandJointID.Palm,
            HandJointID.ThumbMetacarpalJoint, HandJointID.ThumbProximalJoint,
            HandJointID.ThumbDistalJoint, HandJointID.ThumbTip,
            HandJointID.IndexMetacarpal, HandJointID.IndexKnuckle, HandJointID.IndexMiddleJoint,
            HandJointID.IndexDistalJoint, HandJointID.IndexTip,
            HandJointID.MiddleMetacarpal, HandJointID.MiddleKnuckle, HandJointID.MiddleMiddleJoint,
            HandJointID.MiddleDistalJoint, HandJointID.MiddleTip,
            HandJointID.RingMetacarpal, HandJointID.RingKnuckle, HandJointID.RingMiddleJoint,
            HandJointID.RingDistalJoint, HandJointID.RingTip,
            HandJointID.PinkyMetacarpal, HandJointID.PinkyKnuckle, HandJointID.PinkyMiddleJoint,
            HandJointID.PinkyDistalJoint, HandJointID.PinkyTip
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            XRHandSubsystemDescriptor.Register(new XRHandSubsystemDescriptor.Cinfo
            {
                id = Id,
                providerType = typeof(G2XRHandsProvider),
                subsystemTypeOverride = typeof(G2XRHandSubsystem)
            });
        }

        public override void Start() => SetSuspended(false);
        public override void Stop() => SetSuspended(true);
        public override void Destroy() => SetSuspended(true);
        internal void SetSuspended(bool suspended) => after = suspended ? long.MaxValue : Stopwatch.GetTimestamp();

        public override void GetHandLayout(NativeArray<bool> handJointsInLayout)
        {
            for (int i = 0; i < NativeJoints.Length; ++i) handJointsInLayout[i] = true;
        }

        public override Flags TryUpdateHands(XRHandSubsystem.UpdateType updateType,
            ref Pose leftHandRootPose, NativeArray<XRHandJoint> leftHandJoints,
            ref Pose rightHandRootPose, NativeArray<XRHandJoint> rightHandJoints)
        {
            XvXRInput.CopyXRHands(left, right, after, out bool hasLeft, out bool hasRight);
            Flags flags = Flags.None;
            if (WriteHand(Handedness.Left, hasLeft, left, ref leftHandRootPose, leftHandJoints))
                flags |= Flags.LeftHandRootPose | Flags.LeftHandJoints;
            if (WriteHand(Handedness.Right, hasRight, right, ref rightHandRootPose, rightHandJoints))
                flags |= Flags.RightHandRootPose | Flags.RightHandJoints;
            return flags;
        }

        private static bool WriteHand(Handedness side, bool tracked, Pose[] data, ref Pose root,
            NativeArray<XRHandJoint> joints)
        {
            root = Pose.identity;
            tracked = tracked && TryPose(data[(int)HandJointID.Wrist], out root);
            for (int i = 0; i < NativeJoints.Length; ++i)
            {
                Pose pose = Pose.identity;
                bool valid = tracked && TryPose(data[(int)NativeJoints[i]], out pose);
                joints[i] = XRHandProviderUtility.CreateJoint(side,
                    valid ? XRHandJointTrackingState.Pose : XRHandJointTrackingState.None,
                    XRHandJointIDUtility.FromIndex(i), pose);
            }
            return tracked;
        }

        private static bool TryPose(Pose native, out Pose pose)
        {
            pose = Pose.identity;
            float norm = Quaternion.Dot(native.rotation, native.rotation);
            // Reject missing G2 joints (0,0,100), non-finite values and degenerate rotations.
            if (!(native.position.sqrMagnitude < 2500f && norm > 0.25f && norm < 4f)) return false;
            native.rotation = native.rotation.normalized;
            pose = new Pose(native.position, Quaternion.LookRotation(native.up, -native.forward));
            return true;
        }
    }

    [Preserve]
    public sealed class G2XRHandSubsystem : XRHandSubsystem
    {
        internal void SetSuspended(bool value)
        {
            ((G2XRHandsProvider)provider).SetSuspended(value);
            // The subsystem dispatches trackingLost while it is still running.
            if (value && running) TryUpdateHands(UpdateType.Dynamic);
        }
    }
}
