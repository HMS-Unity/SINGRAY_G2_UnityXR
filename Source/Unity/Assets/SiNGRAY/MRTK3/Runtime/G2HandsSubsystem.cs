using System;
using System.Collections.Generic;
using System.Diagnostics;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Subsystems;
using UnityEngine;
using UnityEngine.Scripting;
using UnityEngine.XR;

namespace Singray.Mrtk3
{
    [Preserve]
    [MRTKSubsystem(
        Name = "com.singray.g2.native.hands",
        DisplayName = "SiNGRAY G2 Native Hands",
        Author = "SiNGRAY",
        ProviderType = typeof(NativeProvider),
        SubsystemTypeOverride = typeof(G2HandsSubsystem),
        ConfigType = typeof(BaseSubsystemConfig))]
    public sealed class G2HandsSubsystem : HandsSubsystem
    {
        internal long GetSampleArrival(XRNode hand) => ((NativeProvider)provider).GetSampleArrival(hand);
        internal static bool CaptureRawFrames { get; set; }
        // The opt-in input bridge owns this space. Existing scenes keep their original identity mapping.
        internal static Transform TrackingSpace { get; set; }

        internal bool TryGetDiagnostics(XRNode hand, out Pose[] raw, out HandJointPose[] unity,
            out bool[] valid, out long arrival) =>
            ((NativeProvider)provider).TryGetDiagnostics(hand, out raw, out unity, out valid, out arrival);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            var descriptor = XRSubsystemHelpers.ConstructCinfo<G2HandsSubsystem, HandsSubsystemCinfo>();
            descriptor.IsPhysicalData = true;
            Register(descriptor);
        }

        [Preserve]
        private sealed class NativeProvider : Provider
        {
            private static readonly HandJointID[] JointMap =
            {
                HandJointID.Palm, HandJointID.Wrist,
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

            private sealed class HandFrame
            {
                public readonly Pose[] Native = new Pose[JointMap.Length];
                public readonly Pose[] Raw = new Pose[JointMap.Length];
                public readonly HandJointPose[] Joints = new HandJointPose[JointMap.Length];
                public readonly bool[] Valid = new bool[JointMap.Length];
                public int Frame = -1;
                public long Arrival;
                public bool HasRaw;
                public bool Complete;
            }

            private readonly HandFrame left = new HandFrame();
            private readonly HandFrame right = new HandFrame();

            internal long GetSampleArrival(XRNode hand) => Sample(hand)?.Arrival ?? 0;

            internal bool TryGetDiagnostics(XRNode hand, out Pose[] raw, out HandJointPose[] unity,
                out bool[] valid, out long arrival)
            {
                var data = Sample(hand);
                raw = data?.Raw;
                unity = data?.Joints;
                valid = data?.Valid;
                arrival = data?.Arrival ?? 0;
                return arrival != 0 && data.HasRaw;
            }

            public override bool TryGetEntireHand(XRNode hand, out IReadOnlyList<HandJointPose> jointPoses)
            {
                jointPoses = null;
                var data = Sample(hand);
                if (data == null || !data.Complete)
                    return false;

                jointPoses = data.Joints;
                return true;
            }

            public override bool TryGetJoint(TrackedHandJoint joint, XRNode hand, out HandJointPose jointPose)
            {
                jointPose = default;
                var data = Sample(hand);
                int index = (int)joint;
                if (data == null || (uint)index >= data.Joints.Length || !data.Valid[index])
                    return false;

                jointPose = data.Joints[index];
                return true;
            }

            private HandFrame Sample(XRNode hand)
            {
                if (hand != XRNode.LeftHand && hand != XRNode.RightHand)
                    return null;

                bool isLeft = hand == XRNode.LeftHand;
                var data = isLeft ? left : right;
                if (data.Frame == Time.frameCount)
                    return data;

                data.Frame = Time.frameCount;
                data.Arrival = 0;
                data.HasRaw = false;
                Array.Clear(data.Valid, 0, data.Valid.Length);
                data.Complete = false;
                if (!XvXRInput.TryCopyNativeHand(isLeft, data.Native, out long arrival,
                    CaptureRawFrames ? data.Raw : null, out data.HasRaw))
                    return data;

                if (Stopwatch.GetTimestamp() - arrival > Stopwatch.Frequency / 5)
                    return data;

                data.Arrival = arrival;
                data.Complete = true;
                for (int i = 0; i < JointMap.Length; i++)
                {
                    Pose pose = data.Native[(int)JointMap[i]];
                    data.Valid[i] = IsValidPose(pose);
                    data.Complete &= data.Valid[i];
                    if (data.Valid[i])
                    {
                        // Match the native-to-Unity joint rotation used by the MRTK2 bridge.
                        var rotation = Quaternion.LookRotation(pose.up, -pose.forward);
                        var space = TrackingSpace;
                        if (space != null)
                        {
                            pose.position = space.TransformPoint(pose.position);
                            rotation = space.rotation * rotation;
                        }
                        float radius = i == (int)TrackedHandJoint.IndexTip ? 0.006f : 0.008f;
                        data.Joints[i] = new HandJointPose(pose.position, rotation, radius);
                    }
                }

                return data;
            }

            private static bool IsValidPose(Pose pose)
            {
                Vector3 position = pose.position;
                Quaternion rotation = pose.rotation;
                float scale = Quaternion.Dot(rotation, rotation);
                // The native bridge writes (0, 0, 100) for a missing joint.
                return position.sqrMagnitude < 2500f && scale > 0.25f && scale < 4f;
            }
        }
    }
}
