using System;
using Singray.Foundation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Stream = Singray.G2.SingrayG2SensorStream;
using Frame = Singray.G2.SingrayG2CameraFrame;
using F = Singray.G2.G2Feature;

namespace Singray.G2
{
    public enum G2RgbSize
    {
        [InspectorName("720p (1280 x 720)")] HD720,
        [InspectorName("1080p (1920 x 1080)")] FullHD1080,
        [InspectorName("4K (3840 x 2160)")] UHD4K
    }

    [Serializable]
    public sealed class G2CameraOptions
    {
        [Tooltip("Applied when the next RGB session starts. Close RGB, RGBD and MR before changing size.")]
        public G2RgbSize resolution;
        [Tooltip("Applied when the next ToF session starts.")]
        public SingrayG2TofSettings tof = new SingrayG2TofSettings();
        [Range(0, 3), Tooltip("Channels 2 and 3 require hardware support.")]
        public int fisheyeIndex;
        [Tooltip("Parent of the tracked camera. Leave empty to use the main camera parent.")]
        public Transform trackingOrigin;
        [Tooltip("Request camera permission once when a camera feature is first used.")]
        public bool requestPermission = true;
    }

    /// <summary>
    /// Scene-owned camera readers. All methods run on the Unity main thread.
    /// Textures and point buffers are borrowed and may change or expire on the next tick.
    /// </summary>
    public sealed class G2CameraFeatures : IDisposable
    {
        static readonly F[] Features = { F.Rgb, F.TofDepth, F.TofInfrared, F.Fisheye, F.Rgbd, F.PointCloud, F.MrCapture };
        static readonly Stream[] Streams = { Stream.Rgb, Stream.TofDepth, Stream.TofInfrared };
        static readonly XvCameraStreamType[] NativeStreams = {
            XvCameraStreamType.ARCameraStream, XvCameraStreamType.TofDepthCameraStream, XvCameraStreamType.TofIRCameraStream
        };
        readonly G2SdkManager owner;
        readonly G2CameraOptions defaults = new G2CameraOptions();
        G2CameraOptions Options => owner.cameraOptions ?? defaults;
        SingrayG2Manager api;
        XvCameraManager native;
        bool watching, simulated, rgbd, dense;
        XvRgbdManager mapper;
        G2FisheyeChannel fish;
        int fishIndex = -1;
        readonly bool[] direct = new bool[3];
        readonly Frame[] frames = new Frame[4];
        readonly float[] receivedAt = new float[4];
        readonly bool[] requested = new bool[Features.Length];
        readonly string[] faults = new string[Features.Length];
        readonly float[] lastGood = new float[Features.Length];
        string waiting;
#if UNITY_ANDROID && !UNITY_EDITOR
        float lensAt;
#endif
        Transform origin;
        TofStreamMode previousMode;
        SonyTofLibMode previousSony;
        GameObject mrRoot;
        XvMRVideoCaptureManager compositor;
        ulong rendered;
        RenderTexture mixed;
        float mixedAt;
        float nextCloud, cloudAt;
        Vector2[] samples;
        API.pointer_3dpose[] results;
        Texture2D map;
        Color32[] pixels;
        bool mapDirty;
        const int MapWidth = 320, MapHeight = 192;

        public G2CameraFeatures(G2SdkManager owner)
        {
            this.owner = owner ? owner : throw new ArgumentNullException(nameof(owner));
        }

        /// <summary>Valid world-space points occupy the first PointCount entries.</summary>
        public Vector3[] Points { get; private set; } = Array.Empty<Vector3>();
        public int PointCount { get; private set; }

        static int Slot(F feature)
        {
            int i = (int)feature - (int)F.Rgb;
            if (i >= 0 && i < Features.Length && Features[i] == feature) return i;
            return Array.IndexOf(Features, feature);
        }
        bool Wants(F feature)
        {
            int i = Slot(feature);
            return i >= 0 && requested[i] && faults[i] == null;
        }

        public string Status(F feature)
        {
            int i = Slot(feature);
            if (i < 0 || !requested[i]) return "Off";
            if (faults[i] != null) return faults[i];
            if (waiting != null) return waiting;
            if (!IsLive(feature)) return "Waiting for frames";
            if (feature == F.PointCloud && !dense) return simulated ? "Simulated RGBD points" : "Sampled RGBD points";
            return simulated ? "Simulated" : "Live";
        }

        public bool IsLive(F feature)
        {
            if (!Wants(feature) || waiting != null || !watching) return false;
            switch (feature)
            {
                case F.Rgb: return Fresh(0);
                case F.TofDepth: return Fresh(1);
                case F.TofInfrared: return Fresh(2);
                case F.Fisheye: return simulated ? Fresh(3) : fish != null && fish.State == G2FisheyeChannel.ReaderState.Live && fish.Texture;
                case F.Rgbd: return rgbd && Fresh(0, .5f) && Fresh(1, .5f);
                case F.PointCloud: return PointCount > 0 && Time.realtimeSinceStartup - cloudAt < .75f;
                case F.MrCapture: return mixed && mixed.IsCreated() && Time.realtimeSinceStartup - mixedAt < 1.5f;
                default: return false;
            }
        }

        /// <summary>UV mapping for RawImage. Pixel queries use the original frame, before this transform.</summary>
        public static Rect PreviewUv(F feature)
        {
            if (feature == F.Rgb || feature == F.Rgbd) return new Rect(1, 1, -1, -1);
            if (feature == F.TofDepth || feature == F.TofInfrared) return new Rect(0, 1, 1, -1);
            return new Rect(0, 0, 1, 1);
        }

        public Texture GetTexture(F feature)
        {
            if (!IsLive(feature)) return null;
            if (feature == F.MrCapture) return mixed;
            if (feature == F.Fisheye) return simulated ? frames[3].Texture : fish.Texture;
            if (feature == F.PointCloud) return CloudMap();
            return frames[feature == F.Rgbd ? 0 : Slot(feature)].Texture;
        }

        /// <summary>Direct RGB, ToF and the RGB frame used for pixel queries. Use GetTexture for composite outputs.</summary>
        public bool TryGetFrame(F feature, out Frame frame)
        {
            int i = feature == F.Rgbd ? 0 : Slot(feature);
            frame = default;
            if (i < 0 || i >= 3 || !IsLive(feature)) return false;
            frame = frames[i];
            return true;
        }

        public bool TryGetRgbPixelWorldPosition(Vector2 pixel, out Vector3 position)
        {
            position = default;
            if (!api || !TryGetFrame(F.Rgbd, out var frame) || !(pixel.x >= 0 && pixel.x < frame.Width &&
                pixel.y >= 0 && pixel.y < frame.Height)) return false;
            try
            {
                if (!api.TryGetRgbPixelWorldPosition(pixel, out var point) || !Valid(point)) return false;
                position = origin ? origin.TransformPoint(point) : point;
                return true;
            }
            catch (Exception e) { Fail(F.Rgbd, e.Message); return false; }
        }

        /// <summary>Returns whether G2 accepted the lens request. It does not report focus lock.</summary>
        public bool TrySetAutoFocus(bool automatic)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!api || simulated || !IsLive(F.Rgb) || Time.realtimeSinceStartup < lensAt) return false;
            lensAt = Time.realtimeSinceStartup + .7f;
            try { return api.IsSdkReady && (automatic ? API.xslam_zoom_lens() : API.xslam_prime_lens()); }
            catch (Exception e) { Debug.LogWarning("[G2 Camera] Lens request failed: " + e.Message, owner); }
#endif
            return false;
        }

        bool Fresh(int index, float age = 1.5f) =>
            frames[index].Texture && Time.realtimeSinceStartup - receivedAt[index] < age;

        void OnFrame(Stream stream, Frame frame)
        {
            if (!watching || !frame.Texture || frame.Width <= 0 || frame.Height <= 0 ||
                !(frame.Timestamp > 0) || double.IsInfinity(frame.Timestamp)) return;
            int i = Array.IndexOf(Streams, stream);
            if (i == -1 && simulated && fishIndex >= 0 && stream == SimulatedEye) i = 3;
            if (i < 0 || (i < 3 && !direct[i] && !(i < 2 && rgbd)) || frame.Timestamp <= frames[i].Timestamp) return;
            frames[i] = frame;
            receivedAt[i] = Time.realtimeSinceStartup;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        static bool permissionRequested;
#endif
        bool Permitted()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!api.IsSimulation && !UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera))
            {
                if (Options.requestPermission && !permissionRequested)
                {
                    permissionRequested = true;
                    UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera);
                }
                return false;
            }
#endif
            return true;
        }

        public void Tick(Func<F, bool> wanted)
        {
            if (!owner || wanted == null) { Dispose(); return; }
            float now = Time.realtimeSinceStartup;
            bool any = false;
            for (int i = 0; i < Features.Length; ++i)
            {
                bool value = wanted(Features[i]);
                if (requested[i] != value) { requested[i] = value; faults[i] = null; lastGood[i] = now; }
                any |= value && faults[i] == null;
            }
            if (!any) { Close(); return; }
            try
            {
                if (watching && (!api || simulated != api.IsSimulation))
                {
                    // Backend replacement invalidates all prior registrations. Do not issue
                    // StopSensor or StopRgbd against a new backend that we do not own.
                    if (api) api.CameraFrameArrived -= OnFrame;
                    api = null;
                    Close();
                    for (int i = 0; i < lastGood.Length; ++i) lastGood[i] = now;
                }
                if (!api) api = SingrayG2Manager.Instance;
                bool permitted = Permitted();
                if (!permitted || !api.IsSdkReady)
                {
                    waiting = !permitted ? "Camera permission required" : "Waiting for G2";
                    Close();
                    for (int i = 0; i < lastGood.Length; ++i) lastGood[i] = now;
                    return;
                }
                waiting = null;
                if (!watching)
                {
                    simulated = api.IsSimulation;
                    var eye = Camera.main;
                    origin = Options.trackingOrigin ? Options.trackingOrigin : eye ? eye.transform.parent : null;
                    api.CameraFrameArrived += OnFrame;
                    watching = true;
                }
                Reconcile();
                if (fish != null)
                {
                    if (fish.Poll()) owner.Diagnostics.RecordFisheye(fish);
                    if (!fish.IsOpen) Fail(F.Fisheye, "Fisheye " + fish.State);
                }
                if (Wants(F.PointCloud) && now >= nextCloud)
                {
                    nextCloud = now + (dense ? .1f : .25f);
                    try { PollCloud(now); } catch (Exception e) { Fail(F.PointCloud, e.Message); }
                }
                if (now - cloudAt > .75f) PointCount = 0;
                for (int i = 0; i < Features.Length; ++i)
                {
                    if (!requested[i] || faults[i] != null) continue;
                    if (IsLive(Features[i])) lastGood[i] = now;
                    else if (now - lastGood[i] > 12f) Fail(Features[i], "No fresh data. Toggle to retry.");
                }
            }
            catch (Exception e)
            {
                for (int i = 0; i < Features.Length; ++i)
                    if (requested[i] && faults[i] == null) faults[i] = "Camera session failed. Toggle to retry.";
                Debug.LogWarning("[G2 Camera] " + e.Message, owner);
                Close();
            }
        }

        void Fail(F feature, string reason)
        {
            faults[Slot(feature)] = reason;
            Debug.LogWarning("[G2 Camera] " + feature + ": " + reason, owner);
        }

        bool UsingRgb => direct[0] || rgbd || compositor;
        bool UsingTof => direct[1] || direct[2] || rgbd || dense;
        bool SampleCloud => Wants(F.PointCloud) && (Wants(F.TofDepth) || Wants(F.TofInfrared) || Wants(F.Rgbd));

        void Reconcile()
        {
            if (simulated && Wants(F.MrCapture)) Fail(F.MrCapture, "MR requires the G2 player.");
            if (!simulated && !native && (Wants(F.Rgb) || Wants(F.TofDepth) || Wants(F.TofInfrared) ||
                Wants(F.Rgbd) || Wants(F.PointCloud) || Wants(F.MrCapture)))
            {
                // The facade creates its camera manager lazily on the first native stream query.
                api.IsSensorRunning(Stream.Rgb);
                native = Object.FindObjectOfType<XvCameraManager>();
                if (!native) throw new InvalidOperationException("Camera service missing.");
            }

            if (!UsingTof && (Wants(F.TofDepth) || Wants(F.TofInfrared) || Wants(F.Rgbd) || Wants(F.PointCloud)))
            {
                if (api.IsSensorRunning(Stream.TofDepth) || api.IsSensorRunning(Stream.TofInfrared) ||
                    XvCaptureLease.HasOwners(NativeStreams[1]) || XvCaptureLease.HasOwners(NativeStreams[2]))
                {
                    foreach (var feature in new[] { F.TofDepth, F.TofInfrared, F.Rgbd, F.PointCloud })
                        if (Wants(feature)) Fail(feature, "ToF is in use by another reader.");
                }
                else
                {
                    var parameters = Options.tof ?? defaults.tof;
                    api.ConfigureTof(new SingrayG2TofSettings { resolution = parameters.resolution,
                        frameRate = parameters.frameRate, enableInfraredGamma = parameters.enableInfraredGamma });
                }
            }
            if (!UsingRgb && (Wants(F.Rgb) || Wants(F.Rgbd) || Wants(F.MrCapture) || SampleCloud))
            {
                if (api.IsSensorRunning(Stream.Rgb) || XvCaptureLease.HasOwners(NativeStreams[0]))
                {
                    if (SampleCloud) Fail(F.PointCloud, "Shared cloud needs an available RGB camera.");
                    foreach (var feature in new[] { F.Rgb, F.Rgbd, F.MrCapture })
                        if (Wants(feature)) Fail(feature, "RGB is in use by another reader.");
                }
                else
                {
                    api.ConfigureRgb(new SingrayG2RgbSettings {
                        resolution = Options.resolution == G2RgbSize.UHD4K ? SingrayG2RgbResolution.R3840x2160 :
                            Options.resolution == G2RgbSize.FullHD1080 ? SingrayG2RgbResolution.R1920x1080 :
                            SingrayG2RgbResolution.R1280x720
                    });
                }
            }

            bool useMapping = Wants(F.Rgbd) || SampleCloud;
            bool useDense = Wants(F.PointCloud) && !useMapping;
            if (!useDense && dense) SetDense(false);
            if (!Wants(F.MrCapture) && mrRoot) StopMr();
            if (!useMapping && rgbd) SetMapping(false);

            // On the simulation backend RGBD starts and stops the direct streams itself.
            // Reconcile after closing it so independent direct requests survive.
            for (int i = 0; i < Streams.Length; ++i)
                SetDirect(i, Wants(Features[i]));
            if (useMapping && !rgbd) SetMapping(true);
            if (useDense && !dense) SetDense(true);
            if (!Wants(F.PointCloud) && (PointCount != 0 || map)) ClearCloud();
            if (!ReferenceEquals(compositor, null) && !compositor) StopMr();
            if (Wants(F.MrCapture) && !compositor)
            {
                try { StartMr(); }
                catch (Exception e) { StopMr(); Fail(F.MrCapture, e.Message); }
            }
            if (!UsingRgb) frames[0] = default;
            if (!rgbd && !direct[1]) frames[1] = default;
            if (!direct[2]) frames[2] = default;
            if (fishIndex >= 0 && (!Wants(F.Fisheye) || fishIndex != Options.fisheyeIndex)) StopFish();
            if (Wants(F.Fisheye) && fishIndex < 0) StartFish();
        }

        void SetDirect(int index, bool enabled)
        {
            if (enabled == direct[index])
            {
                if (enabled && simulated && !api.IsSensorRunning(Streams[index])) api.StartSensor(Streams[index]);
                return;
            }
            if (enabled)
            {
                if (simulated) api.StartSensor(Streams[index]);
                else native.AcquireCapture(NativeStreams[index], this);
                direct[index] = true;
            }
            else
            {
                direct[index] = false;
                if (!simulated) XvCameraManager.ReleaseCapture(NativeStreams[index], this);
                else if (api && !(rgbd && index < 2)) api.StopSensor(Streams[index]);
            }
        }

        void SetMapping(bool enabled)
        {
            if (enabled)
            {
                api.StartRgbd();
                rgbd = true;
                if (!simulated) mapper = Object.FindObjectOfType<XvRgbdManager>();
            }
            else
            {
                rgbd = false;
                mapper = null;
                if (api) api.StopRgbd();
            }
        }

        void SetDense(bool enabled)
        {
            ClearCloud();
            if (enabled)
            {
                if (native)
                {
                    previousMode = native.XvTofCameraParameter.tofStreamMode;
                    previousSony = native.XvTofCameraParameter.sonyTofLibMode;
                }
                dense = true;
                if (simulated) api.StartTofPointCloud();
                else native.AcquireTofPointCloud(this);
            }
            else
            {
                dense = false;
                if (simulated && api)
                {
                    api.StopTofPointCloud();
                    if (!direct[1]) api.StopSensor(Stream.TofDepth);
                }
                if (native)
                {
                    try { native.ReleaseTofPointCloud(this); }
                    finally
                    {
                        native.XvTofCameraParameter.tofStreamMode = previousMode;
                        native.XvTofCameraParameter.sonyTofLibMode = previousSony;
                    }
                }
            }
        }

        Stream SimulatedEye => fishIndex == 0 ? Stream.LeftTrackingCamera : Stream.RightTrackingCamera;
        void StartFish()
        {
            int index = Options.fisheyeIndex;
            if (index < 0 || index > 3 || (simulated && index > 1))
            {
                Fail(F.Fisheye, simulated ? "Simulation supports channels 0 and 1." : "Choose channel 0 to 3.");
                return;
            }
            if (simulated && api.IsSensorRunning(index == 0 ? Stream.LeftTrackingCamera : Stream.RightTrackingCamera))
            {
                Fail(F.Fisheye, "Fisheye channel in use.");
                return;
            }
            fishIndex = index;
            lastGood[Slot(F.Fisheye)] = Time.realtimeSinceStartup;
            if (simulated) api.StartSensor(SimulatedEye);
            else
            {
                fish = new G2FisheyeChannel(index);
                fish.Start();
            }
        }

        void StopFish()
        {
            var stream = SimulatedEye;
            var previous = fish;
            bool held = fishIndex >= 0;
            fishIndex = -1;
            frames[3] = default;
            fish = null;
            previous?.Dispose();
            if (simulated && held && api) api.StopSensor(stream);
        }

        void StartMr()
        {
            var prefab = Resources.Load<GameObject>("XvMRVideoCaptureManager");
            var eye = Camera.main;
            if (!prefab || !eye) throw new InvalidOperationException("MR needs its capture prefab and a MainCamera.");
            // Configure the camera before the compositor caches its culling mask in Awake.
            mrRoot = new GameObject("G2 MR Capture");
            mrRoot.SetActive(false);
            mrRoot.transform.SetParent(origin, false);
            var instance = Object.Instantiate(prefab, mrRoot.transform, false);
            compositor = instance.GetComponent<XvMRVideoCaptureManager>();
            var background = instance.GetComponentInChildren<RawImage>(true);
            if (!compositor || !compositor.BgCamera || !background)
                throw new InvalidOperationException("The MR capture prefab is incomplete.");
            background.material = null;
            background.uvRect = PreviewUv(F.Rgb);
            background.raycastTarget = false;
            var camera = compositor.BgCamera;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.cullingMask = (eye.cullingMask & ~(1 << 5)) | (1 << background.gameObject.layer);
            mrRoot.SetActive(true);
            compositor.CaptureType = CaptureType.MR;
            rendered = compositor.FrameSequence;
            RenderPipelineManager.endCameraRendering += EndCamera;
            Camera.onPostRender += AfterRender;
            compositor.AcquireCapture(this);
        }

        void EndCamera(ScriptableRenderContext context, Camera camera) => AfterRender(camera);

        void AfterRender(Camera camera)
        {
            if (!compositor || camera != compositor.BgCamera || !compositor.HasFrame ||
                compositor.FrameSequence == rendered || !camera.targetTexture) return;
            rendered = compositor.FrameSequence;
            mixed = camera.targetTexture;
            mixedAt = Time.realtimeSinceStartup;
        }

        void StopMr()
        {
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Camera.onPostRender -= AfterRender;
            mixed = null;
            var previous = compositor;
            compositor = null;
            try { if (previous) previous.ReleaseCapture(this); }
            finally
            {
                if (mrRoot) { mrRoot.SetActive(false); Object.Destroy(mrRoot); }
                mrRoot = null;
            }
        }

        static bool Valid(Vector3 point) => point.sqrMagnitude > 1e-10f && point.sqrMagnitude < float.PositiveInfinity;

        void AddPoint(Vector3 point, in Matrix4x4 toWorld)
        {
            if (!Valid(point)) return;
            Points[PointCount++] = toWorld.MultiplyPoint3x4(point);
        }

        void PollCloud(float now)
        {
            Matrix4x4 toWorld = origin ? origin.localToWorldMatrix : Matrix4x4.identity;
            if (dense)
            {
                if (!api.TryGetTofPointCloud(out var data) || data == null || data.Length == 0) return;
                if (Points.Length < data.Length) Points = new Vector3[data.Length];
                PointCount = 0;
                for (int i = 0; i < data.Length; ++i) AddPoint(data[i], in toWorld);
            }
            else
            {
                // Dense ToF cannot own the depth reader at the same time as a depth/IR stream.
                // Sample registered RGBD points instead, with one native batch call.
                if (!rgbd || !Fresh(0, .5f) || !Fresh(1, .5f)) return;
                int width = frames[0].Width, height = frames[0].Height;
                const int count = 32 * 18;
                if (samples == null) samples = new Vector2[count];
                if (results == null) results = new API.pointer_3dpose[count];
                if (Points.Length < count) Points = new Vector3[count];
                for (int i = 0; i < count; ++i)
                    samples[i] = new Vector2(Mathf.Floor((i % 32 + .5f) * width / 32), Mathf.Floor((i / 32 + .5f) * height / 18));
                if (!simulated && (!mapper || !mapper.GetRgbPixelPoseList(samples, ref results))) return;
                PointCount = 0;
                for (int i = 0; i < count; ++i)
                {
                    if (simulated)
                    {
                        if (api.TryGetRgbPixelWorldPosition(samples[i], out var value)) AddPoint(value, in toWorld);
                    }
                    else if (results[i].isValid) AddPoint(results[i].pointerPose, in toWorld);
                }
            }
            cloudAt = now;
            mapDirty = true;
        }

        Texture CloudMap()
        {
            if (!map)
            {
                map = new Texture2D(MapWidth, MapHeight, TextureFormat.RGBA32, false) { name = "G2 point cloud" };
                pixels = new Color32[MapWidth * MapHeight];
                mapDirty = true;
            }
            if (!mapDirty) return map;
            mapDirty = false;
            Array.Clear(pixels, 0, pixels.Length);
            var eye = Camera.main;
            var position = eye ? eye.transform.position : Vector3.zero;
            var yaw = eye ? Quaternion.Euler(0, -eye.transform.eulerAngles.y, 0) : Quaternion.identity;
            int stride = Math.Max(1, PointCount / 16384);
            for (int i = 0; i < PointCount; i += stride)
            {
                Vector3 delta = yaw * (Points[i] - position);
                int x = Mathf.FloorToInt(MapWidth * .5f + delta.x * 48f), y = Mathf.FloorToInt(delta.z * 48f);
                if (x < 0 || x >= MapWidth || y < 0 || y >= MapHeight) continue;
                pixels[y * MapWidth + x] = Color.Lerp(Color.cyan, Color.yellow, (delta.y + 1.5f) * .5f);
            }
            map.SetPixels32(pixels);
            map.Apply(false, false);
            return map;
        }

        void ClearCloud()
        {
            PointCount = 0;
            nextCloud = 0;
            if (map) Object.Destroy(map);
            map = null;
            pixels = null;
        }

        static void Release(Action stop)
        {
            try { stop(); }
            catch (Exception e) { Debug.LogWarning("[G2 Camera] Release failed: " + e.Message); }
        }

        void Close()
        {
            if (!watching) return;
            watching = false;
            if (api) api.CameraFrameArrived -= OnFrame;
            if (mrRoot || !ReferenceEquals(compositor, null)) Release(StopMr);
            if (fishIndex >= 0) Release(StopFish);
            if (dense) Release(() => SetDense(false));
            if (rgbd) Release(() => SetMapping(false));
            for (int i = 0; i < Streams.Length; ++i)
                if (direct[i]) Release(() => SetDirect(i, false));
            ClearCloud();
            Array.Clear(frames, 0, frames.Length);
            native = null;
            origin = null;
            api = null;
        }

        public void Dispose()
        {
            Close();
            Array.Clear(requested, 0, requested.Length);
            Array.Clear(faults, 0, faults.Length);
            Points = Array.Empty<Vector3>();
            waiting = null;
            api = null;
        }
    }
}
