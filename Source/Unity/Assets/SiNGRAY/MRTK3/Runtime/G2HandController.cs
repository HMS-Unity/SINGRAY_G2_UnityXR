using MixedReality.Toolkit;
using MixedReality.Toolkit.Input;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Singray.Mrtk3
{
    [DefaultExecutionOrder(XRInteractionUpdateOrder.k_Controllers)]
    public sealed class G2HandController : XRBaseController
    {
        private const float PinchClose = 0.027f;
        private const float PinchOpen = 0.041f;
        private const double PinchCloseSeconds = 0.025;
        private const double PinchOpenSeconds = 0.10;
        private readonly HandRay handRay = new HandRay(0.035f);
        private HandRay palmRay;
        private G2HandsSubsystem nativeHands;
        private long lastPinchSample;
        private long pinchCandidateSince;
        private bool pinchArmed;
        private bool pinched;
        private bool previousTracking;
        private float pinchStrength;
        private Pose palm;
        private Pose tip;
        private Pose pinchPose;
        private Pose aimPose;
        private Vector3 rawAimDirection;
        private Vector2 aimOffset;

        [field: SerializeField] public XRNode Hand { get; set; }
        public Handedness Handedness => Hand == XRNode.LeftHand ? Handedness.Left : Handedness.Right;
        public bool Tracked { get; private set; }
        public bool Pinched => pinched;
        public Pose IndexTip => tip;
        public Pose PinchPose => pinchPose;
        public Pose AimPose => aimPose;
        public Pose Palm => palm;
        internal Pose DiagnosticHead { get; private set; }
        internal Vector3 DiagnosticDirection => rawAimDirection;
        internal long DiagnosticArrival { get; private set; }

        internal void UsePalmRayDirection() => palmRay = new HandRay(0.035f);

        public bool TryCalibrateLeftAim(Transform head, Vector3 target, out Vector2 offset)
        {
            offset = default;
            if (Hand != XRNode.LeftHand || !Tracked)
                return false;

            Vector3 current = head.InverseTransformDirection(rawAimDirection);
            Vector3 desired = head.InverseTransformDirection((target - aimPose.position).normalized);
            if (current.z <= 0f || desired.z <= 0f || Vector3.Angle(current, desired) > 40f)
                return false;

            aimOffset = offset = GetAimAngles(desired) - GetAimAngles(current);
            return true;
        }

        protected override void UpdateTrackingInput(XRControllerState state)
        {
            var hands = XRSubsystemHelpers.HandsAggregator;
            var camera = Camera.main;
            if (hands == null || camera == null ||
                !hands.TryGetJoint(TrackedHandJoint.Palm, Hand, out var palmJoint) ||
                !hands.TryGetJoint(TrackedHandJoint.IndexProximal, Hand, out var knuckle) ||
                !hands.TryGetJoint(TrackedHandJoint.IndexTip, Hand, out var index) ||
                !hands.TryGetJoint(TrackedHandJoint.ThumbTip, Hand, out var thumb))
            {
                Tracked = false;
                ResetPinch();
                state.inputTrackingState = InputTrackingState.None;
                ReportTracking();
                return;
            }

            Tracked = true;
            palm = palmJoint.Pose;
            tip = index.Pose;
            pinchPose = new Pose(Vector3.Lerp(thumb.Position, index.Position, 0.35f), palm.rotation);
            handRay.Update(knuckle.Position, -palm.up, camera.transform, Handedness);
            var ray = handRay.Ray;
            if (palmRay != null)
            {
                // Keep the visual origin at the knuckle and use the palm to aim, as in the G2 Launcher.
                palmRay.Update(palm.position, -palm.up, camera.transform, Handedness);
                ray.direction = palmRay.Ray.direction;
            }
            rawAimDirection = ray.direction;
            if (aimOffset != Vector2.zero)
                ray.direction = ApplyAimOffset(camera.transform, ray.direction);
            aimPose = new Pose(ray.origin, Quaternion.LookRotation(ray.direction, camera.transform.up));

            float distance = Vector3.Distance(index.Position, thumb.Position);
            nativeHands ??= XRSubsystemHelpers.GetFirstRunningSubsystem<G2HandsSubsystem>();
            long sample = nativeHands != null && nativeHands.running ? nativeHands.GetSampleArrival(Hand) : 0;
            if (G2HandsSubsystem.CaptureRawFrames)
            {
                DiagnosticHead = new Pose(camera.transform.position, camera.transform.rotation);
                DiagnosticArrival = sample;
            }
            UpdatePinch(distance, sample != 0 ? sample : Stopwatch.GetTimestamp());
            pinchStrength = pinched ? 1f : (pinchArmed ? Mathf.InverseLerp(PinchOpen, PinchClose, distance) : 0f);
            Transform parent = transform.parent;
            state.position = parent != null ? parent.InverseTransformPoint(palm.position) : palm.position;
            state.rotation = parent != null ? Quaternion.Inverse(parent.rotation) * palm.rotation : palm.rotation;
            state.inputTrackingState = InputTrackingState.Position | InputTrackingState.Rotation;
            ReportTracking();
        }

        protected override void UpdateInput(XRControllerState state)
        {
            state.selectInteractionState.SetFrameState(pinched, pinchStrength);
            state.uiPressInteractionState.SetFrameState(pinched, pinchStrength);
        }

        private static Vector2 GetAimAngles(Vector3 direction) => new Vector2(
            Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg,
            Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg);

        private Vector3 ApplyAimOffset(Transform head, Vector3 direction)
        {
            Vector2 angles = GetAimAngles(head.InverseTransformDirection(direction)) + aimOffset;
            float yaw = angles.x * Mathf.Deg2Rad;
            float pitch = Mathf.Clamp(angles.y, -89f, 89f) * Mathf.Deg2Rad;
            float horizontal = Mathf.Cos(pitch);
            return head.TransformDirection(new Vector3(Mathf.Sin(yaw) * horizontal, Mathf.Sin(pitch), Mathf.Cos(yaw) * horizontal));
        }

        private void UpdatePinch(float distance, long sample)
        {
            if (sample == lastPinchSample)
                return;
            if (lastPinchSample != 0 && (sample < lastPinchSample || sample - lastPinchSample > Stopwatch.Frequency / 5))
                ResetPinch();
            lastPinchSample = sample;

            // Confirm both transitions over fresh tracking samples. Momentary fingertip separation
            // during a held pinch must not release and re-arm the interactor.
            bool opening = pinched || !pinchArmed;
            if (opening ? distance < PinchOpen : distance > PinchClose)
            {
                pinchCandidateSince = 0;
                return;
            }

            if (pinchCandidateSince == 0)
                pinchCandidateSince = sample;
            double seconds = (double)(sample - pinchCandidateSince) / Stopwatch.Frequency;
            if (seconds < (opening ? PinchOpenSeconds : PinchCloseSeconds))
                return;

            if (pinched || !opening)
                Debug.Log($"[G2-MRTK3] PINCH_EDGE hand={Hand} state={(opening ? "open" : "closed")} distanceMm={distance * 1000f:F1} confirmedMs={seconds * 1000:F0}");
            pinchArmed = true;
            pinched = !opening;
            pinchCandidateSince = 0;
        }

        private void ResetPinch()
        {
            pinchArmed = false;
            pinched = false;
            pinchStrength = 0f;
            pinchCandidateSince = 0;
            lastPinchSample = 0;
        }

        private void ReportTracking()
        {
            if (Tracked != previousTracking)
            {
                Debug.Log($"[G2-MRTK3] {Hand} tracking={(Tracked ? "acquired" : "lost")}");
                previousTracking = Tracked;
            }
        }
    }
}
