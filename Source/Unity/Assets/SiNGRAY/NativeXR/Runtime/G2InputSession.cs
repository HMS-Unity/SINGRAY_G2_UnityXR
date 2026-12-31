using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;

namespace Singray.NativeXR
{
    /// <summary>Owns three Unity Input System devices. Publish tracking-space samples on the main thread.</summary>
    public sealed class G2InputSession : IDisposable
    {
        public G2HeadDevice Head { get; private set; }
        public G2HandDevice Left { get; private set; }
        public G2HandDevice Right { get; private set; }
        private bool headValid, leftValid, rightValid;

        public G2InputSession()
        {
            // Never take over an existing headset or duplicate a hand on a second rig.
            foreach (var device in InputSystem.devices)
                if (device is XRHMD || device is XRController)
                    throw new InvalidOperationException("An XR headset or controller is already present. Disable the other XR input source before starting G2 input.");
            G2InputLayouts.Register();
            try
            {
                Head = InputSystem.AddDevice<G2HeadDevice>();
                Left = InputSystem.AddDevice<G2HandDevice>();
                InputSystem.SetDeviceUsage(Left, CommonUsages.LeftHand);
                Right = InputSystem.AddDevice<G2HandDevice>();
                InputSystem.SetDeviceUsage(Right, CommonUsages.RightHand);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Publish(G2HeadState head, G2HandState left, G2HandState right)
        {
            if (Head == null) throw new ObjectDisposedException(nameof(G2InputSession));
            bool tracked = IsValid(head);
            if (tracked || headValid)
                InputSystem.QueueStateEvent(Head, tracked ? head : default);
            headValid = tracked;
            PublishHand(Left, left, ref leftValid);
            PublishHand(Right, right, ref rightValid);
        }

        private static void PublishHand(G2HandDevice hand, G2HandState state, ref bool previous)
        {
            bool tracked = IsValid(state);
            if (tracked || previous)
                InputSystem.QueueStateEvent(hand, tracked ? state : default);
            previous = tracked;
        }

        public static bool IsValid(G2HeadState head) =>
            head.isTracked > 0 && Valid(head.centerEyePosition, head.centerEyeRotation)
            && Valid(head.leftEyePosition, head.leftEyeRotation) && Valid(head.rightEyePosition, head.rightEyeRotation);

        public static bool IsValid(G2HandState state) =>
            state.isTracked > 0 && Valid(state.devicePosition, state.deviceRotation)
            && Valid(state.pointerPosition, state.pointerRotation)
            && Finite(state.indexTipPosition) && Finite(state.pinchPosition)
            && state.trigger >= 0 && state.trigger <= 1 && state.grip >= 0 && state.grip <= 1;

        private static bool Finite(Vector3 v) => v.sqrMagnitude < float.PositiveInfinity;

        private static bool Valid(Vector3 position, Quaternion rotation)
        {
            float norm = Quaternion.Dot(rotation, rotation);
            return Finite(position) && norm > 0.99f && norm < 1.01f;
        }

        public void Dispose()
        {
            if (Right?.added == true) InputSystem.RemoveDevice(Right);
            if (Left?.added == true) InputSystem.RemoveDevice(Left);
            if (Head?.added == true) InputSystem.RemoveDevice(Head);
            Right = Left = null;
            Head = null;
        }
    }
}
