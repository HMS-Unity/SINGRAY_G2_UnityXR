using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.InputSystem.XR;
using UnityEngine.Scripting;
using UnityEngine.XR;
using UnityInput = UnityEngine.InputSystem.InputSystem;

namespace Singray.NativeXR
{
    public static class G2InputLayouts
    {
        internal const int PoseTracking = (int)(InputTrackingState.Position | InputTrackingState.Rotation);

        /// <summary>Register the layouts before adding devices. Re-registering a layout rebuilds live devices.</summary>
        public static void Register()
        {
            if (UnityInput.LoadLayout(nameof(G2HeadDevice)) == null)
                UnityInput.RegisterLayout<G2HeadDevice>();
            if (UnityInput.LoadLayout(nameof(G2HandDevice)) == null)
                UnityInput.RegisterLayout<G2HandDevice>();
        }
    }

    [Preserve]
    [InputControlLayout(stateType = typeof(G2HeadState), displayName = "G2 Head",
        isGenericTypeOfDevice = false, updateBeforeRender = true)]
    public sealed class G2HeadDevice : XRHMD
    {
    }

    /// <summary>All poses are relative to the tracking origin. The default state clears tracking.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 120)]
    public struct G2HeadState : IInputStateTypeInfo
    {
        public FourCC format => new FourCC('G', '2', 'H', 'D');

        [FieldOffset(0), InputControl(layout = "Integer", usage = "TrackingState")]
        public int trackingState;
        [FieldOffset(4), InputControl(layout = "Button", usage = "IsTracked", format = "FLT")]
        public float isTracked;
        [FieldOffset(8), InputControl(layout = "Vector3", usage = "DevicePosition")]
        public Vector3 devicePosition;
        [FieldOffset(20), InputControl(layout = "Quaternion", usage = "DeviceRotation")]
        public Quaternion deviceRotation;
        [FieldOffset(36), InputControl(layout = "Vector3", usage = "LeftEyePosition")]
        public Vector3 leftEyePosition;
        [FieldOffset(48), InputControl(layout = "Quaternion", usage = "LeftEyeRotation")]
        public Quaternion leftEyeRotation;
        [FieldOffset(64), InputControl(layout = "Vector3", usage = "RightEyePosition")]
        public Vector3 rightEyePosition;
        [FieldOffset(76), InputControl(layout = "Quaternion", usage = "RightEyeRotation")]
        public Quaternion rightEyeRotation;
        [FieldOffset(92), InputControl(layout = "Vector3", usage = "CenterEyePosition")]
        public Vector3 centerEyePosition;
        [FieldOffset(104), InputControl(layout = "Quaternion", usage = "CenterEyeRotation")]
        public Quaternion centerEyeRotation;

        public static G2HeadState Tracked(Pose center, Pose left, Pose right) => new G2HeadState
        {
            trackingState = G2InputLayouts.PoseTracking,
            isTracked = 1f,
            devicePosition = center.position,
            deviceRotation = center.rotation,
            leftEyePosition = left.position,
            leftEyeRotation = left.rotation,
            rightEyePosition = right.position,
            rightEyeRotation = right.rotation,
            centerEyePosition = center.position,
            centerEyeRotation = center.rotation
        };
    }

    /// <summary>Assign the LeftHand or RightHand usage to each device when adding it.</summary>
    [Preserve]
    [InputControlLayout(stateType = typeof(G2HandState), displayName = "G2 Hand",
        commonUsages = new[] { "LeftHand", "RightHand" }, isGenericTypeOfDevice = false, updateBeforeRender = true)]
    public sealed class G2HandDevice : XRController
    {
        public Vector3Control pointerPosition { get; private set; }
        public QuaternionControl pointerRotation { get; private set; }
        public Vector3Control indexTipPosition { get; private set; }
        public Vector3Control pinchPosition { get; private set; }
        public AxisControl trigger { get; private set; }
        public ButtonControl triggerPressed { get; private set; }
        public AxisControl grip { get; private set; }
        public ButtonControl gripPressed { get; private set; }

        protected override void FinishSetup()
        {
            base.FinishSetup();
            pointerPosition = GetChildControl<Vector3Control>(nameof(pointerPosition));
            pointerRotation = GetChildControl<QuaternionControl>(nameof(pointerRotation));
            indexTipPosition = GetChildControl<Vector3Control>(nameof(indexTipPosition));
            pinchPosition = GetChildControl<Vector3Control>(nameof(pinchPosition));
            trigger = GetChildControl<AxisControl>(nameof(trigger));
            triggerPressed = GetChildControl<ButtonControl>(nameof(triggerPressed));
            grip = GetChildControl<AxisControl>(nameof(grip));
            gripPressed = GetChildControl<ButtonControl>(nameof(gripPressed));
        }
    }

    /// <summary>Tracking-space palm and aim poses. The default state releases both buttons and clears tracking.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 104)]
    public struct G2HandState : IInputStateTypeInfo
    {
        public FourCC format => new FourCC('G', '2', 'H', 'N');

        [FieldOffset(0), InputControl(layout = "Integer", usage = "TrackingState")]
        public int trackingState;
        [FieldOffset(4), InputControl(layout = "Button", usage = "IsTracked", format = "FLT")]
        public float isTracked;
        [FieldOffset(8), InputControl(layout = "Vector3", usage = "DevicePosition")]
        public Vector3 devicePosition;
        [FieldOffset(20), InputControl(layout = "Quaternion", usage = "DeviceRotation")]
        public Quaternion deviceRotation;
        [FieldOffset(36), InputControl(layout = "Vector3", usage = "PointerPosition", noisy = true)]
        public Vector3 pointerPosition;
        [FieldOffset(48), InputControl(layout = "Quaternion", usage = "PointerRotation", noisy = true)]
        public Quaternion pointerRotation;
        [FieldOffset(64), InputControl(layout = "Vector3", usage = "IndexTipPosition", noisy = true)]
        public Vector3 indexTipPosition;
        [FieldOffset(76), InputControl(layout = "Vector3", usage = "PinchPosition", noisy = true)]
        public Vector3 pinchPosition;
        [FieldOffset(88), InputControl(layout = "Axis", usage = "Trigger")]
        public float trigger;
        [FieldOffset(92), InputControl(layout = "Button", usage = "TriggerButton", alias = "triggerButton", format = "FLT")]
        public float triggerPressed;
        [FieldOffset(96), InputControl(layout = "Axis", usage = "Grip", alias = "squeeze")]
        public float grip;
        [FieldOffset(100), InputControl(layout = "Button", usage = "GripButton", aliases = new[] { "gripButton", "squeezePressed" }, format = "FLT")]
        public float gripPressed;

        public static G2HandState Tracked(Pose palm, Pose aim, Vector3 indexTip, Vector3 pinchPosition,
            float strength, bool pressed)
        {
            // Both controller bindings represent the same pinch. Preserve the caller's debounced button state.
            float amount = Mathf.Clamp01(strength);
            float button = pressed ? 1f : 0f;
            return new G2HandState
            {
                trackingState = G2InputLayouts.PoseTracking,
                isTracked = 1f,
                devicePosition = palm.position,
                deviceRotation = palm.rotation,
                pointerPosition = aim.position,
                pointerRotation = aim.rotation,
                indexTipPosition = indexTip,
                pinchPosition = pinchPosition,
                trigger = amount,
                triggerPressed = button,
                grip = amount,
                gripPressed = button
            };
        }
    }
}
