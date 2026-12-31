using System;
using System.Collections.Generic;
using Singray.Engine;
using Singray.InputSystem;
using UnityEngine;
#if UNITY_EDITOR
using MixedReality.Toolkit.Input;
using MixedReality.Toolkit.Input.Simulation;
using UnityEngine.XR.Interaction.Toolkit;
#endif

namespace Singray.G2
{
    // Values are serialized in scenes and module prefabs. Append new features at the end.
    public enum G2Feature
    {
        KeyInput, HandTracking, StaticGesture, Rgb, TofDepth, TofInfrared, Fisheye,
        Rgbd, PointCloud, MrCapture, QrCode, AprilTag, SpatialMap, MeshScan, PlaneDetection,
        Calibration, DeviceDiagnostics
    }

    // Existing interactive samples retain ownership of their streams and detector sessions.
    public interface IG2SensorPanel { bool UsesSpatialTools { get; } }

    [DisallowMultipleComponent, RequireComponent(typeof(SingrayKeyInput))]
    [DefaultExecutionOrder(-31000), AddComponentMenu("SiNGRAY/G2 SDK Manager")]
    public sealed class G2SdkManager : MonoBehaviour
    {
        [SerializeField] int startup = 3;
        public G2CameraOptions cameraOptions = new G2CameraOptions();
        [Min(.01f)] public float qrWidthMeters = .16f, aprilTagWidthMeters = .16f;
        public bool aprilTagFisheye;
        [Range(0,1)] public float tagConfidence;
        public static G2SdkManager Active { get; private set; }
        public SingrayKeyInput Keys { get; private set; }
        public G2CameraFeatures Cameras { get; private set; }
        public G2SpatialFeatures Spatial { get; private set; }
        public G2GeometryFeatures Geometry { get; private set; }
        public G2Calibration Calibration { get; private set; }
        public G2DeviceDiagnostics Diagnostics { get; private set; }
        public G2DeviceState DeviceState => Diagnostics?.State ?? G2DeviceState.Stopped;
        public bool IsReady => DeviceState == G2DeviceState.Ready || DeviceState == G2DeviceState.Simulated;
        public event Action<G2DeviceState> StateChanged;
        public event Action DeviceConnected;
        public event Action DeviceDisconnected;
        public event Action Initialized;
        public event Action<SingrayG2SensorStream, SingrayG2CameraFrame> CameraFrameArrived;
        public event Action<string> ErrorOccurred;

        internal bool ObserveFrames => CameraFrameArrived != null;
        internal void NotifyFrame(SingrayG2SensorStream stream, SingrayG2CameraFrame frame)
        {
            try { CameraFrameArrived?.Invoke(stream, frame); }
            catch (Exception e) { Debug.LogException(e, this); }
        }
        internal void NotifyError(string error)
        {
            try { ErrorOccurred?.Invoke(error); }
            catch (Exception e) { Debug.LogException(e, this); }
        }
        internal void NotifyState(G2DeviceState state, bool connected, bool disconnected)
        {
            if (!IsReady) Calibration?.Clear();
            try
            {
                if (connected) DeviceConnected?.Invoke();
                if (disconnected) DeviceDisconnected?.Invoke();
                StateChanged?.Invoke(state);
                if (IsReady) Initialized?.Invoke();
            }
            catch (Exception e) { Debug.LogException(e, this); }
        }
        [Tooltip("Show scan outlines in tracking space. Turn off for data only.")]
        public bool showGeometry = true;
        G2Feature? panelScan;
        internal void SelectPanelScan(G2Feature? feature)
        {
            if (HasSpatialPanel && (!feature.HasValue || IsGeometry(feature.Value))) panelScan = feature;
        }
        public string LastInput { get; private set; } = "Waiting for input";
        public bool HasPanel { get; private set; }
        public bool HasSpatialPanel { get; private set; }

        readonly List<G2FeatureModule> requests = new List<G2FeatureModule>();
        Func<G2Feature,bool> filter;
        bool paused, conflict;
        int modules;
#if !UNITY_EDITOR
        XvDeviceManager device;
#endif
        bool? appliedHands;
#if UNITY_EDITOR
        InputSimulator simulator;
        ControllerSimulationMode leftMode, rightMode;

        // MRTK updates its Bezier handles with world-space inertia, even when the
        // simulated mouse hand disappears or reappears at a different position.
        // Keep the official endpoints and reticle. Only restyle the unselected line.
        sealed class SimulatedHandLine
        {
            readonly MRTKRayInteractor ray;
            readonly MRTKLineVisual visual;
            readonly BezierInertia inertia;
            readonly LineRenderer line;
            readonly bool left;
            Vector3[] points;

            internal SimulatedHandLine(MRTKRayInteractor ray, MRTKLineVisual visual,
                BezierInertia inertia, LineRenderer line, bool left)
            {
                this.ray = ray;
                this.visual = visual;
                this.inertia = inertia;
                this.line = line;
                this.left = left;
            }

            internal void Draw(InputSimulator simulator)
            {
                var settings = left ? simulator.LeftControllerSettings : simulator.RightControllerSettings;
                if (settings == null || settings.SimulationMode != ControllerSimulationMode.ArticulatedHand ||
                    !ray || !ray.isActiveAndEnabled || ray.lineType != XRRayInteractor.LineType.StraightLine ||
                    !visual || !visual.isActiveAndEnabled || !inertia || !inertia.isActiveAndEnabled ||
                    !line || !line.enabled || !line.useWorldSpace || ray.hasSelection || ray.HasUISelection) return;

                int count = line.positionCount;
                if (count < 3) return;
                Vector3 start = line.GetPosition(0);
                Vector3 end = line.GetPosition(count - 1);
                float distance = Vector3.Distance(start, end);
                if (!(distance > 0.0001f) || float.IsInfinity(distance)) return;
                if (points == null || points.Length != count) points = new Vector3[count];
                points[0] = start;
                points[count - 1] = end;
                // Keep the dense samples near the hand on an empty ten-metre ray.
                // The official no-target gradient fades out within the first few vertices.
                float spacing = ray.TryGetHitInfo(out _, out _, out _, out _) ? 1f : Mathf.Min(1f, 1f / distance);
                for (int i = 1; i < count - 1; i++)
                {
                    float t = i / (float)(count - 1);
                    points[i] = Vector3.Lerp(start, end, Mathf.Lerp(t * t * t, t, spacing));
                }
                line.SetPositions(points);
            }
        }

        readonly List<SimulatedHandLine> simulatedLines = new List<SimulatedHandLine>(2);

        void BindSimulatedLines()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            foreach (var rig in root.GetComponentsInChildren<Singray.NativeXR.G2MrtkRig>(true))
            {
                if (!rig.Origin || rig.Origin.gameObject.scene != gameObject.scene) continue;
                foreach (var ray in rig.Origin.GetComponentsInChildren<MRTKRayInteractor>(true))
                {
                    var controller = ray.GetComponentInParent<ArticulatedHandController>(true);
                    if (!controller || !ray.TryGetComponent<MRTKLineVisual>(out var visual)) continue;
                    var bend = ray.GetComponentInChildren<BezierInertia>(true);
                    if (!bend || bend.transform.parent != ray.transform || !bend.TryGetComponent<LineRenderer>(out var line)) continue;
                    simulatedLines.Add(new SimulatedHandLine(ray, visual, bend, line, controller.HandNode == UnityEngine.XR.XRNode.LeftHand));
                }
            }
            if (simulatedLines.Count != 0) Application.onBeforeRender += DrawSimulatedLines;
        }

        [BeforeRenderOrder(XRInteractionUpdateOrder.k_BeforeRenderLineVisual + 1)]
        void DrawSimulatedLines()
        {
            if (!simulator || !simulator.isActiveAndEnabled || paused || !IsRequested(G2Feature.HandTracking)) return;
            foreach (var entry in simulatedLines) entry.Draw(simulator);
        }
#endif
        static int Bit(G2Feature f) => 1 << (int)f;
        const int SensorBits = (1 << (int)G2Feature.QrCode) - (1 << (int)G2Feature.Rgb);
        const int TagBits = (1 << (int)G2Feature.QrCode) | (1 << (int)G2Feature.AprilTag);
        const int ScanBits = (1 << (int)G2Feature.MeshScan) | (1 << (int)G2Feature.PlaneDetection);
        const int DepthBits = (1 << (int)G2Feature.TofDepth) | (1 << (int)G2Feature.TofInfrared) |
                              (1 << (int)G2Feature.Rgbd) | (1 << (int)G2Feature.PointCloud);
        static bool IsGeometry(G2Feature f) => (Bit(f) & ScanBits) != 0;
        public bool IsConfigured(G2Feature feature) => (startup & Bit(feature)) != 0;
        public bool IsRequested(G2Feature feature) => panelScan == feature || ((startup | modules) & Bit(feature)) != 0;
        public bool HasModule(G2Feature feature) => (modules & Bit(feature)) != 0;

        public static int WithFeature(int mask, G2Feature feature, bool on)
        {
            if (!on)
            {
                if (feature == G2Feature.HandTracking) mask &= ~Bit(G2Feature.StaticGesture);
                return mask & ~Bit(feature);
            }
            if (feature == G2Feature.StaticGesture) mask |= Bit(G2Feature.HandTracking);
            if ((Bit(feature) & TagBits) != 0) mask &= ~(SensorBits | TagBits | ScanBits);
            if ((Bit(feature) & SensorBits) != 0) mask &= ~TagBits;
            if (IsGeometry(feature)) mask &= ~(ScanBits | DepthBits | TagBits);
            if ((Bit(feature) & DepthBits) != 0) mask &= ~ScanBits;
            return mask | Bit(feature);
        }

        public void SetFeature(G2Feature feature, bool on)
        {
            startup = WithFeature(startup, feature, on);
            if (Active == this && !paused) ApplyInput();
        }

        internal bool Contains(G2FeatureModule module) => requests.Contains(module);
        internal void Register(G2FeatureModule module, bool on)
        {
            if (!on) requests.Remove(module);
            else if (!requests.Contains(module)) requests.Add(module);
            modules = 0;
            foreach (var r in requests)
                if (r && r.isActiveAndEnabled) modules |= Bit(r.Feature);
            if (HasModule(G2Feature.StaticGesture)) modules |= Bit(G2Feature.HandTracking);
            if (Active == this && !paused) ApplyInput();
        }

        bool Wanted(G2Feature feature)
        {
            if (paused || !IsRequested(feature)) return false;
            if (IsGeometry(feature))
            {
                if (HasPanel) return HasSpatialPanel && panelScan == feature;
                if (((startup | modules) & TagBits) != 0) return false;
                return feature != G2Feature.PlaneDetection || !IsRequested(G2Feature.MeshScan);
            }
            if ((Bit(feature) & TagBits) != 0 && Geometry.Draining) return false;
            if ((Bit(feature) & DepthBits) != 0 &&
                (((startup | modules) & ScanBits) != 0 || Geometry.Draining)) return false;
            if (HasPanel && ((SensorBits | TagBits) & Bit(feature)) != 0) return false;
            if (HasSpatialPanel && feature == G2Feature.SpatialMap) return false;
            if (feature == G2Feature.StaticGesture && !IsRequested(G2Feature.HandTracking)) return false;
            if ((Bit(feature) & SensorBits) != 0 && ((startup | modules) & TagBits) != 0) return false;
            return true;
        }

        public string Status(G2Feature feature)
        {
            if (!IsRequested(feature)) return "Off";
            if (Active != this || paused) return "Inactive";
            if (!Wanted(feature))
                return HasPanel ? "Use sample panel" : ((startup | modules) & TagBits) != 0 ?
                    "Paused by detector" : "Waiting for scan";
            if (feature == G2Feature.Calibration) return Calibration.Status;
            if (feature == G2Feature.DeviceDiagnostics) return Diagnostics.Status;
            if (!IsReady && feature != G2Feature.KeyInput) return "G2 / " + DeviceState;
            if (IsGeometry(feature)) return Geometry.Status(feature);
            if (feature == G2Feature.KeyInput)
                return conflict ? "Check duplicate input" : Keys && Keys.IsListening ?
                    (Keys.IsSimulation ? "Simulation" : "Listening") : "Waiting for input";
            if (feature == G2Feature.HandTracking)
            {
#if UNITY_EDITOR
                return simulator ? "MRTK simulation" : "No simulator";
#else
                return device && device.needStartGesture ? "Tracking requested" : "Waiting for G2";
#endif
            }
            return (Bit(feature) & SensorBits) != 0 ? Cameras.Status(feature) : Spatial.Status(feature);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOwner() { Active = null; }

        void OnEnable()
        {
            Keys = GetComponent<SingrayKeyInput>();
            if (Active && Active != this)
            {
                Keys.enabled = false;
                Debug.LogError("[G2] Keep one G2 SDK Manager in loaded scenes.", this);
                enabled = false;
                return;
            }
            Active = this;
            paused = false;
            filter = Wanted;
            Cameras ??= new G2CameraFeatures(this);
            Spatial ??= new G2SpatialFeatures(this);
            Geometry ??= new G2GeometryFeatures(this);
            Calibration ??= new G2Calibration(this);
            Diagnostics ??= new G2DeviceDiagnostics(this);
            Diagnostics.Start();
            conflict = false;
            HasPanel = HasSpatialPanel = false;
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var listener in root.GetComponentsInChildren<SingrayKeyInput>(true))
                    if (listener != Keys && listener.enabled) conflict = true;
                foreach (var panel in root.GetComponentsInChildren<IG2SensorPanel>(true))
                {
                    HasPanel = true;
                    HasSpatialPanel |= panel.UsesSpatialTools;
                }
#if UNITY_EDITOR
                if (!simulator) simulator = root.GetComponentInChildren<InputSimulator>(true);
#else
                if (!device) device = root.GetComponentInChildren<XvDeviceManager>(true);
#endif
            }
            if (conflict) Debug.LogWarning("[G2] Another key input is present. Use SiNGRAY > Project Setup before binding events.", this);
#if UNITY_EDITOR
            if (simulator)
            {
                leftMode = simulator.LeftControllerSettings.SimulationMode;
                rightMode = simulator.RightControllerSettings.SimulationMode;
                BindSimulatedLines();
            }
#endif
            Keys.KeyDown += Remember;
            Keys.KeyUp += Remember;
            Keys.KeyClick += Remember;
            Keys.KeyCancelled += Remember;
            Keys.KnobRotated += RememberKnob;
            ApplyInput();
        }

        void Remember(SingrayKeyEvent e) => LastInput = e.Key + "  /  " + e.Action;
        void RememberKnob(SingrayKnobEvent e) => LastInput = "Knob " + e.Steps;
#if UNITY_ANDROID && !UNITY_EDITOR
        bool holdHands;
        internal void PreparePlaneTransition()
        {
            holdHands = true;
            try { ApplyInput(); }
            finally { holdHands = false; }
        }
#endif
        void ApplyInput()
        {
            bool keys = !conflict && Wanted(G2Feature.KeyInput);
            if (Keys && Keys.enabled != keys) Keys.enabled = keys;
            bool hands = Wanted(G2Feature.HandTracking);
#if UNITY_ANDROID && !UNITY_EDITOR
            hands &= !G2PlaneScanner.Changing && !holdHands;
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            if (hands && !IsReady) return;
#endif
            if (appliedHands == hands) return;
#if UNITY_EDITOR
            if (simulator)
            {
                simulator.LeftControllerSettings.SimulationMode = hands ? leftMode : ControllerSimulationMode.Disabled;
                simulator.RightControllerSettings.SimulationMode = hands ? rightMode : ControllerSimulationMode.Disabled;
            }
#elif UNITY_ANDROID
            if (device)
            {
                if (!hands)
                {
                    if (device.needStartGesture && device.isActiveAndEnabled)
                        device.ChangeGetureStatus(false);
                    device.needStartGesture = false;
                }
                else if (!device.needStartGesture)
                {
                    // A stopped device keeps its previous start latch. Re-arm it through
                    // the device API once tracking is ready, including after resume.
                    if (!device.isActiveAndEnabled || !device.ChangeGetureStatus(true)) return;
                }
            }
#endif
            appliedHands = hands;
        }

        void Update()
        {
            if (Active != this || paused) return;
            bool wasReady = IsReady;
            Diagnostics.Tick();
            if (Active != this || paused) return;
            if (!IsReady)
            {
                // Release owned consumers only once. The native SDK owns USB and reconnect.
                if (wasReady) { appliedHands = null; Release(); }
                return;
            }
            ApplyInput();
            // Retire a previous scan before allowing another reader to claim ToF.
            bool scan = Wanted(G2Feature.MeshScan), plane = Wanted(G2Feature.PlaneDetection);
            if (!scan && !plane) Geometry.Tick(false, false);
            if (Active != this || paused) return;
            // Stop previous owners before starting the next kind of reader.
            if (((startup | modules) & TagBits) != 0)
            {
                Cameras.Tick(filter);
                Spatial.Tick(filter);
            }
            else
            {
                Spatial.Tick(filter);
                Cameras.Tick(filter);
            }
            if ((scan || plane) && Active == this && !paused) Geometry.Tick(scan, plane);
        }

        void OnApplicationPause(bool value)
        {
            if (Active != this || paused == value) return;
            paused = value;
            Diagnostics.Suspend(value);
            ApplyInput();
            if (value) Release();
        }

        void Release()
        {
            try { Cameras?.Dispose(); }
            finally
            {
                try { Spatial?.Dispose(); }
                finally { Geometry?.Dispose(); }
            }
        }

        void OnDisable()
        {
            if (Active != this) return;
            if (Keys)
            {
                Keys.KeyDown -= Remember;
                Keys.KeyUp -= Remember;
                Keys.KeyClick -= Remember;
                Keys.KeyCancelled -= Remember;
                Keys.KnobRotated -= RememberKnob;
                Keys.enabled = false;
            }
            paused = true;
            ApplyInput();
#if UNITY_EDITOR
            Application.onBeforeRender -= DrawSimulatedLines;
            simulatedLines.Clear();
            if (simulator)
            {
                simulator.LeftControllerSettings.SimulationMode = leftMode;
                simulator.RightControllerSettings.SimulationMode = rightMode;
            }
#endif
            appliedHands = null;
            requests.Clear();
            modules = 0;
            panelScan = null;
            Diagnostics?.Stop();
            Calibration?.Clear();
            Active = null;
            Release();
        }
    }
}
