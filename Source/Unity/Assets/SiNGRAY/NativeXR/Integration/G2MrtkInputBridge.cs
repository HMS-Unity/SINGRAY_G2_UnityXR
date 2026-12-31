using System;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Input;
using UnityEngine.XR;
using Singray.Engine;
using Singray.Mrtk3;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace Singray.NativeXR
{
    /// <summary>Reads the existing G2 rig. Does not update hardware, move a camera, or drive an interactor.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(500)]
    public sealed class G2MrtkInputBridge : MonoBehaviour
    {
        [SerializeField] private bool officialMrtkHands;
        [SerializeField] private G2Mrtk3HandRig hands;
        private PolyfillHandRayPoseSource leftAim, rightAim;
        private bool leftSelect, rightSelect;
        public bool UsesOfficialHands => officialMrtkHands;
        [SerializeField] private XROrigin origin;
        [SerializeField] private XvXRManager native;
        [SerializeField] private Camera leftEye;
        [SerializeField] private Camera rightEye;
        private G2InputSession session;
        private G2XRDeviceHost devices;
        private Transform space;
        private bool paused;
#if UNITY_EDITOR
        internal G2HeadState EditorHead { get; set; }
#endif

        internal bool HeadTracked { get; private set; }
        internal bool LeftTracked { get; private set; }
        internal bool RightTracked { get; private set; }
        public G2InputSession Session => session;
        public bool IsConfigured => (officialMrtkHands || hands != null) && native != null && origin != null &&
            origin.Camera != null && leftEye != null && rightEye != null && leftEye != rightEye &&
            origin.Camera != leftEye && origin.Camera != rightEye && origin.CameraFloorOffsetObject != null;

        public bool Matches(XROrigin rig, XvXRManager manager) =>
            origin == rig && native == manager && leftEye && rightEye &&
            leftEye.transform.IsChildOf(manager.transform) && rightEye.transform.IsChildOf(manager.transform) &&
            leftEye.TryGetComponent<XvXREye>(out var l) && l.eye == XvXRManager.Eye.Left &&
            rightEye.TryGetComponent<XvXREye>(out var r) && r.eye == XvXRManager.Eye.Right;

        public void Configure(G2Mrtk3HandRig rig, XROrigin xrOrigin, XvXRManager manager, Camera left, Camera right)
        {
            if (session != null || devices != null) throw new InvalidOperationException("Disable the input bridge before configuring it.");
            officialMrtkHands = false;
            hands = rig;
            origin = xrOrigin;
            native = manager;
            leftEye = left;
            rightEye = right;
        }

        public void ConfigureOfficial(XROrigin xrOrigin, XvXRManager manager, Camera left, Camera right)
        {
            Configure(null, xrOrigin, manager, left, right);
            officialMrtkHands = true;
        }

        private void OnEnable()
        {
            if (!IsConfigured)
            {
                Debug.LogError("[G2-NATIVE-XR] Configure the native camera, both eyes and hand rig before enabling input.", this);
                enabled = false;
                return;
            }

            space = origin.CameraFloorOffsetObject.transform;
            if ((space.lossyScale - Vector3.one).sqrMagnitude > 0.000001f)
            {
                Debug.LogError("[G2-NATIVE-XR] The tracking space must use unit scale (metres).", this);
                enabled = false;
                return;
            }

            try
            {
                // The native XR provider also populates the Input System. Never register a second set.
                devices = GetComponent<G2XRDeviceHost>();
                if (devices == null) session = new G2InputSession();
                G2HandsSubsystem.TrackingSpace = space;
                if (officialMrtkHands)
                {
                    leftAim = new PolyfillHandRayPoseSource { Hand = Handedness.Left };
                    rightAim = new PolyfillHandRayPoseSource { Hand = Handedness.Right };
                    leftSelect = rightSelect = false;
                }
                paused = false;
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                enabled = false;
            }
        }

        private void OnDisable()
        {
            if (session == null && devices == null) return;
            G2HandsSubsystem.TrackingSpace = null;
            session?.Dispose();
            session = null;
            devices?.Publish(default, default, default);
            devices = null;
            space = null;
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused) { leftSelect = rightSelect = false; Publish(default, default, default); }
        }

        private void Publish(G2HeadState head, G2HandState left, G2HandState right)
        {
            HeadTracked = head.isTracked > 0;
            LeftTracked = left.isTracked > 0;
            RightTracked = right.isTracked > 0;
            if (devices != null) devices.Publish(head, left, right);
            else session?.Publish(head, left, right);
        }

        private void LateUpdate()
        {
            if ((session == null && devices == null) || paused) return;
            if (!IsConfigured || space == null
#if !UNITY_EDITOR
                || !native.isActiveAndEnabled || !native.IsVRMode
#endif
                )
            {
                Publish(default, default, default);
                return;
            }

            bool headTracked = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            double confidence = 0;
            headTracked = native.GetDevice() != null && native.GetDevice().isReadFed &&
                          API.xslam_ready() && API.xslam_get_pose_confidence(ref confidence) && confidence > 0;
#endif
            var head = headTracked ? G2HeadState.Tracked(Local(origin.Camera.transform), Local(leftEye.transform),
                Local(rightEye.transform)) : default;
#if UNITY_EDITOR
            if (devices != null) head = EditorHead;
#endif
            if (officialMrtkHands)
            {
                // Source joints come directly from the physical MRTK hands subsystem.
                // Never read controller actions back into the devices that supply those actions.
                Publish(head, ReadOfficial(XRNode.LeftHand, leftAim, ref leftSelect),
                    ReadOfficial(XRNode.RightHand, rightAim, ref rightSelect));
            }
            else Publish(head, ReadHand(hands.LeftHand?.Controller), ReadHand(hands.RightHand?.Controller));
        }

        private G2HandState ReadOfficial(XRNode node, PolyfillHandRayPoseSource ray, ref bool pressed)
        {
            var aggregator = XRSubsystemHelpers.HandsAggregator;
            if (aggregator == null || !aggregator.running || Camera.main != origin.Camera ||
                !aggregator.TryGetJoint(TrackedHandJoint.Palm, node, out var palm) ||
                !aggregator.TryGetJoint(TrackedHandJoint.IndexTip, node, out var tip) ||
                !aggregator.TryGetPinchingPoint(node, out var pinch) || !ray.TryGetPose(out var aim))
            {
                pressed = false;
                return default;
            }
            // Mirror ArticulatedHandController's 3.0.0 select hysteresis for bound XRI actions.
            if (!aggregator.TryGetPinchProgress(node, out _, out _, out float amount) ||
                float.IsNaN(amount) || float.IsInfinity(amount)) amount = 0;
            pressed = amount >= (pressed ? 0.9f : 1f);
            return G2HandState.Tracked(Local(palm.Pose), Local(aim), space.InverseTransformPoint(tip.Position),
                space.InverseTransformPoint(pinch.Position), amount, pressed);
        }

        private G2HandState ReadHand(G2HandController hand)
        {
            if (!hands.isActiveAndEnabled || hand == null || !hand.isActiveAndEnabled || !hand.Tracked)
                return default;
            // Relay the same debounced select state used by the existing interactors.
            return G2HandState.Tracked(Local(hand.Palm), Local(hand.AimPose),
                space.InverseTransformPoint(hand.IndexTip.position), space.InverseTransformPoint(hand.PinchPose.position),
                hand.selectInteractionState.value, hand.Pinched);
        }

        private Pose Local(Transform node) => Local(new Pose(node.position, node.rotation));
        private Pose Local(Pose pose) => new Pose(space.InverseTransformPoint(pose.position),
            Quaternion.Inverse(space.rotation) * pose.rotation);
    }
}
