using System;
using System.Runtime.InteropServices;
using Singray.Engine;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace Singray.NativeXR
{
    /// <summary>One XR camera, two calibrated Unity views, one G2 native presentation.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(G2XRDeviceHost))]
#if UNITY_EDITOR
    [DefaultExecutionOrder(-30900)]
#else
    [DefaultExecutionOrder(400)]
#endif
    public sealed class G2XRDisplayHost : MonoBehaviour
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Eye
        {
            public Vector3 position;
            public Quaternion rotation;
            public Matrix4x4 projection;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Layout
        {
            public int width, height;
            public Eye left, right;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct Statistics
        {
            public int populated, submitted, width, height, errors;
        }
        [DllImport("G2NativeXRDisplay", CallingConvention = CallingConvention.Cdecl)]
        private static extern int G2XRConfigureDisplay(ref Layout layout, int size);
        [DllImport("G2NativeXRDisplay", CallingConvention = CallingConvention.Cdecl)]
        private static extern int G2XRDisplayStats(out Statistics result, int size);

        [SerializeField] private XROrigin origin;
        [SerializeField] private Camera nativeCamera;
        public XROrigin Origin => origin;
        public Camera NativeCamera => nativeCamera;
        public Camera SourceCamera => origin != null ? origin.Camera : null;
        public bool IsConfigured => SourceCamera != null && nativeCamera != null &&
            nativeCamera.GetComponent<XvXRStereoController>() != null;
        public XRDisplaySubsystem Display { get; private set; }
        public int PreparedFrames { get; private set; }
        public int LastRenderFrame { get; private set; } = -1;

        private static G2XRDisplayHost owner;
        private G2NativeXRLoader loader;
        private G2XRDeviceHost input;
        private Camera source;
        private XvXRStereoController controller;
        private XvXRManager manager;
        private Transform left, right;
        private StereoTargetEyeMask originalEyes;
        private Pose originalPose;
        private Behaviour driver, legacyDriver;
        private int layoutSize, statsSize;
        private bool paused;
#if !UNITY_EDITOR
        private bool calibrated;
#endif
        private int missed, passFrame = -1, passes;

        public void Configure(XROrigin xrOrigin, Camera trackingCamera)
        {
            origin = xrOrigin;
            nativeCamera = trackingCamera;
        }

        public bool TryGetStatistics(out Statistics result)
        {
            result = default;
            return Display != null && Display.running && G2XRDisplayStats(out result, statsSize) == 1;
        }

#if UNITY_EDITOR
        private void Awake()
        {
            // A migrated customer scene has no sample preview script. Never load the
            // Android tracking library or render the auxiliary cameras in Editor Play Mode.
            if (!IsConfigured) return;
            var tracking = nativeCamera.GetComponentInParent<XvXRManager>();
            if (tracking == null) return;
            foreach (var item in tracking.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (item == null || item.GetType().Assembly != typeof(XvXRManager).Assembly) continue;
                var ns = item.GetType().Namespace;
                if (item is XvCenterManager || ns == "Singray.Engine" || ns == "Singray") item.enabled = false;
            }
            foreach (var camera in tracking.GetComponentsInChildren<Camera>(true))
                if (camera != SourceCamera) camera.enabled = false;
            var nativeInput = FindObjectOfType<XvXRInput>();
            if (nativeInput != null && nativeInput.GetComponent<G2XRHands>() != null) nativeInput.enabled = false;
        }
#endif

        private void OnEnable()
        {
#if G2_ATW_COMPARE && UNITY_ANDROID && !UNITY_EDITOR
            if (G2AtwComparison.Direct)
            {
                enabled = false;
                return;
            }
#endif
            if (owner != null || !IsConfigured || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset) ||
                SourceCamera.targetTexture != null || SourceCamera.orthographic ||
                (SourceCamera.TryGetComponent<UniversalAdditionalCameraData>(out var data) &&
                 (!data.allowXRRendering || data.renderType != CameraRenderType.Base)))
            {
                Fail("Expected one G2 display and an XR-enabled URP Base camera without a target texture.");
                return;
            }
            controller = nativeCamera.GetComponent<XvXRStereoController>();
            manager = nativeCamera.GetComponentInParent<XvXRManager>();
            foreach (var eye in nativeCamera.GetComponentsInChildren<XvXREye>(true))
            {
                if (eye.eye == XvXRManager.Eye.Left) left = eye.transform;
                if (eye.eye == XvXRManager.Eye.Right) right = eye.transform;
            }
            if (left == null || right == null || manager == null)
            {
                Fail("Missing G2 tracking rig or eye transforms.");
                return;
            }
            owner = this;
            layoutSize = Marshal.SizeOf<Layout>();
            statsSize = Marshal.SizeOf<Statistics>();
            input = GetComponent<G2XRDeviceHost>();
            source = SourceCamera;
            originalEyes = source.stereoTargetEye;
            originalPose = new Pose(source.transform.localPosition, source.transform.localRotation);
            source.stereoTargetEye = StereoTargetEyeMask.Both;
            if (source != nativeCamera)
            {
                // The native SDK already computes the pose used for submission. Avoid a
                // second before-render write from a previous frame's input device.
                foreach (var component in source.GetComponents<Behaviour>())
                {
                    if (!component.enabled) continue;
                    if (component is UnityEngine.InputSystem.XR.TrackedPoseDriver) driver = component;
                    else if (component.GetType().FullName == "UnityEngine.SpatialTracking.TrackedPoseDriver") legacyDriver = component;
                    else continue;
                    component.enabled = false;
                }
            }
            RenderPipelineManager.endCameraRendering += CameraFinished;
            paused = false;
        }

        private void LateUpdate()
        {
            if (paused || !input.Running || source == null || nativeCamera == null)
            {
                if (Display != null) Release();
                return;
            }
            if (missed >= 5)
            {
                Fail("No complete XR stereo pair. Restoring native eye rendering.");
                return;
            }
            if (source != nativeCamera)
            {
                nativeCamera.nearClipPlane = source.nearClipPlane;
                nativeCamera.farClipPlane = source.farClipPlane;
#if !UNITY_EDITOR
                source.transform.SetPositionAndRotation(nativeCamera.transform.position, nativeCamera.transform.rotation);
#endif
            }
            if (!TryLayout(out var layout))
            {
                if (Display != null) Release();
                return;
            }
            try
            {
                bool starting = Display == null;
                if (starting)
                {
                    loader = XRGeneralSettings.Instance.Manager.activeLoader as G2NativeXRLoader;
                    Display = loader?.CreateDisplay();
                    if (Display == null)
                    {
                        Fail("Cannot create the G2 display. Check the provider manifest and competing loaders.");
                        return;
                    }
                }
                if (G2XRConfigureDisplay(ref layout, layoutSize) != 1)
                {
                    Fail("Invalid G2 eye layout or incompatible display plugin.");
                    return;
                }
                if (!starting) return;
                Display.Start();
                if (!Display.running)
                {
                    Fail("The G2 XR display did not start.");
                    return;
                }
                controller.XRRenderCamera = source;
#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
                G2DisplayTrace.Begin(this);
#endif
#if !UNITY_EDITOR
                XvXRPostRender.PrepareStereoSubmission = Prepare;
#endif
                Debug.Log($"[G2-XR-DISPLAY] Started {Display.SubsystemDescriptor.id} {layout.width}x{layout.height} per eye.");
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

#if UNITY_EDITOR
        private static readonly bool Preview1920 = Environment.GetEnvironmentVariable("G2_VALIDATE_ATW_1920") == "1";
#endif
        private bool TryLayout(out Layout layout)
        {
#if UNITY_EDITOR
            layout = Preview1920 ? new Layout { width = 1920, height = 1200 } : new Layout { width = 960, height = 540 };
            var projection = Matrix4x4.Perspective(50, (float)layout.width / layout.height, source.nearClipPlane, source.farClipPlane);
            projection.m02 = 0.025f;
            projection.m12 = -0.012f;
            layout.left = new Eye { position = Vector3.left * 0.032f, rotation = Quaternion.identity, projection = projection };
            projection.m02 = -projection.m02;
            layout.right = new Eye { position = Vector3.right * 0.032f, rotation = Quaternion.identity, projection = projection };
            return true;
#else
            layout = default;
            var device = manager.GetDevice();
            if (device == null || !device.isReadFed || !device.isConnected || !manager.IsVRMode ||
                !manager.NativeDistortionCorrectionSupported || XvXRSdkConfig.UseDepth ||
                manager.DistortionCorrection != XvXRManager.DistortionCorrectionMethod.Native ||
                manager.StereoScreen == null)
            {
                calibrated = false;
                return false;
            }
            // Let the SDK apply both calibrated extrinsics once after connection.
            if (!calibrated) { calibrated = true; return false; }
            var a = XvXRManager.GetTexture(true);
            var b = XvXRManager.GetTexture(false);
            if (!Pair(a, b)) return false;
            layout.width = a.width;
            layout.height = a.height;
            layout.left = Relative(left, XvXRManager.Eye.Left);
            layout.right = Relative(right, XvXRManager.Eye.Right);
            return (layout.right.position - layout.left.position).sqrMagnitude > 1e-8f;
#endif
        }

        private Eye Relative(Transform eye, XvXRManager.Eye side) => new Eye
        {
            position = nativeCamera.transform.InverseTransformPoint(eye.position),
            rotation = Quaternion.Inverse(nativeCamera.transform.rotation) * eye.rotation,
            projection = manager.Projection(side)
        };

        private void CameraFinished(ScriptableRenderContext context, Camera camera)
        {
            if (camera != source || Display == null || !Display.running || Display.GetRenderPassCount() != 2) return;
            // URP 14 raises one end event per Base camera pass in multi-pass mode.
            if (passFrame != Time.frameCount)
            {
                passFrame = Time.frameCount;
                passes = 0;
            }
            if (++passes == 2) LastRenderFrame = Time.frameCount;
        }

        private bool Prepare()
        {
            if (paused || Display == null || !Display.running || !manager.GetDevice().isConnected) return false;
            bool complete = LastRenderFrame == Time.frameCount &&
                CopyStereoPair(XvXRManager.GetTexture(true), XvXRManager.GetTexture(false));
#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
            G2DisplayTrace.Prepared(complete, passFrame == Time.frameCount ? passes : 0);
#endif
            if (!complete)
            {
                ++missed;
                return false;
            }
            missed = 0;
            if (++PreparedFrames == 1) Debug.Log("[G2-XR-DISPLAY] First stereo pair copied for native distortion.");
            return true;
        }

        // Keep Unity's display targets separate from the SDK-owned rotating texture ring.
        public bool CopyStereoPair(RenderTexture a, RenderTexture b)
        {
            if (!Pair(a, b) || Display == null || !Display.running || Display.GetRenderPassCount() != 2) return false;
            var l = Display.GetRenderTextureForRenderPass(0);
            var r = Display.GetRenderTextureForRenderPass(1);
            if (!Pair(l, r) || l == a || r == b || l == b || r == a) return false;
            Copy(l, a);
            Copy(r, b);
            return true;
        }

        private static bool Pair(RenderTexture a, RenderTexture b) =>
            a != null && b != null && a != b && a.IsCreated() && b.IsCreated() &&
            a.dimension == TextureDimension.Tex2D && b.dimension == TextureDimension.Tex2D &&
            a.width == b.width && a.height == b.height && a.graphicsFormat == b.graphicsFormat &&
            a.antiAliasing == b.antiAliasing && a.mipmapCount == b.mipmapCount;

        internal static void Copy(RenderTexture from, RenderTexture to)
        {
            if (from.width == to.width && from.height == to.height && from.graphicsFormat == to.graphicsFormat &&
                from.antiAliasing == to.antiAliasing && from.mipmapCount == to.mipmapCount &&
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0)
            {
                Graphics.CopyTexture(from, to);
#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
                G2DisplayTrace.Transfer(false);
#endif
#if G2_ATW_COMPARE && UNITY_ANDROID && !UNITY_EDITOR
                G2AtwComparison.Transfer(false);
#endif
            }
            else
            {
                // Blit binds its destination. Do not leak the right eye into the next render event.
                var previous = RenderTexture.active;
                try { Graphics.Blit(from, to); }
                finally { RenderTexture.active = previous; }
#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
                G2DisplayTrace.Transfer(true);
#endif
#if G2_ATW_COMPARE && UNITY_ANDROID && !UNITY_EDITOR
                G2AtwComparison.Transfer(true);
#endif
            }
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
            if (owner == this) Debug.Log($"[G2-STEREO] pause={value} frame={Time.frameCount}");
#endif
            if (value && owner == this) Release();
        }

        private void Release()
        {
#if G2_DISPLAY_TRACE && UNITY_ANDROID && !UNITY_EDITOR
            G2DisplayTrace.End(this);
#endif
            XvXRPostRender.PrepareStereoSubmission = null;
            if (controller != null) controller.XRRenderCamera = null;
            if (loader != null && Display != null && loader.GetLoadedSubsystem<XRDisplaySubsystem>() == Display)
                loader.ReleaseDisplay();
            Display = null;
            loader = null;
#if !UNITY_EDITOR
            calibrated = false;
#endif
            missed = 0;
            passFrame = -1;
            LastRenderFrame = -1;
        }

        private void Fail(string reason)
        {
            Debug.LogError("[G2-XR-DISPLAY] " + reason, this);
            enabled = false;
        }

        private void OnDisable()
        {
            if (owner != this) return;
            RenderPipelineManager.endCameraRendering -= CameraFinished;
            Release();
            if (source != null)
            {
                source.stereoTargetEye = originalEyes;
                if (source != nativeCamera) source.transform.SetLocalPositionAndRotation(originalPose.position, originalPose.rotation);
            }
            if (driver != null) driver.enabled = true;
            if (legacyDriver != null) legacyDriver.enabled = true;
            driver = legacyDriver = null;
            owner = null;
        }
    }
}
