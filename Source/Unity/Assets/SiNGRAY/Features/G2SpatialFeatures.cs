using System;
using System.IO;
using Singray.Foundation;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;
using Object = UnityEngine.Object;

namespace Singray.G2
{
    /// <summary>A single fresh native result, expressed relative to the rig's tracking origin.</summary>
    public readonly struct G2TagObservation
    {
        public readonly RecognizerMode Mode;
        public readonly int Id;
        public readonly string Text;
        public readonly float Confidence;
        public readonly Pose TrackingPose;

        internal G2TagObservation(RecognizerMode mode, TagDetection detection)
        {
            Mode = mode;
            Id = detection.id;
            Text = mode == RecognizerMode.RGB_QRCode ? XvAprilTag.QrText(detection.qrcode) : string.Empty;
            Confidence = detection.confidence;
            Vector4 q = detection.quaternion;
            TrackingPose = new Pose(detection.translation, new Quaternion(q.x, q.y, q.z, q.w).normalized);
        }
    }

    /// <summary>Main-thread services for one G2 SDK Manager. All native operations require a G2 device.</summary>
    public sealed class G2SpatialFeatures : IDisposable
    {
        readonly G2SdkManager owner;
        GameObject host;
        XvTagRecognizerManager tags;
        XvStaticGestureManager hands;
        XvSpatialMapManager maps;
        G2TagObservation latest;
        RecognizerMode requested;
        float width, switchAfter;
        long sequence, expires;
        bool gestures, mapEnabled, qr, april;
        string detectorStatus = Off, mapStatus = Off;
        const string Off = "Off", Device = "G2 device required", Waiting = "Waiting for G2";
        string saving, loading;
        long beforeReset;
        float nextMatch;
        bool awaitingMatch;
#if UNITY_ANDROID && !UNITY_EDITOR
        // A permission prompt can pause and rebuild the runtime services.
        static bool permissionRequested;
#endif

        public G2SpatialFeatures(G2SdkManager owner)
        {
            this.owner = owner ? owner : throw new ArgumentNullException(nameof(owner));
        }

        public StaticGestureStatus LeftGesture { get; private set; } = StaticGestureStatus.UNKONOW;
        public StaticGestureStatus RightGesture { get; private set; } = StaticGestureStatus.UNKONOW;
        public string LastSavedMap { get; private set; }
        public string LastLoadedMap { get; private set; }
        internal bool MapTransition => loading != null || XvSpatialMapManager.HasPendingOperation;
        public bool IsMapBusy => maps && maps.IsBusy;

        /// <summary>Highest-confidence valid observation in each newly delivered frame.</summary>
        public event Action<G2TagObservation> Detected;
        /// <summary>A save callback was received and the associated map file is nonempty.</summary>
        public event Action<string> MapSaved;
        /// <summary>A load callback, positive match and newer pose were observed. Verify physical alignment.</summary>
        public event Action<string> MapLoaded;

        T Create<T>() where T : MonoBehaviour
        {
            if (!host)
            {
                host = new GameObject("G2 Spatial Services");
                host.transform.SetParent(owner.transform, false);
            }
            return host.AddComponent<T>();
        }

        static bool NativePlayer => Application.platform == RuntimePlatform.Android &&
            !Application.isEditor && !SingrayG2Manager.Instance.IsSimulation;

        public void Tick(Func<G2Feature, bool> wanted)
        {
            if (!owner || !owner.isActiveAndEnabled) return;
            gestures = wanted(G2Feature.StaticGesture) && wanted(G2Feature.HandTracking);
            qr = wanted(G2Feature.QrCode);
            april = wanted(G2Feature.AprilTag);
            bool map = wanted(G2Feature.SpatialMap);
            bool scan = wanted(G2Feature.MeshScan) || wanted(G2Feature.PlaneDetection);
            bool any = gestures || qr || april || map || scan;
            bool native = any && NativePlayer;
            bool ready = native && SingrayG2Manager.Instance.IsSdkReady;
            string pending = native ? Waiting : Device;
            UpdateHands(gestures && ready);
            UpdateMaps(map && native);
            // Submitted saves and switches finish on the shared map callback queue. Leave
            // a pump available to retire that gate if a detector is requested after a pause.
            if (!mapEnabled && native && (qr || april || scan) && XvSpatialMapManager.HasPendingOperation)
            {
                if (!maps) maps = Create<XvSpatialMapManager>();
                maps.enabled = true;
            }
            else if (!mapEnabled && maps && maps.enabled) maps.enabled = false;
            if (map && !native) mapStatus = Device;
            if (map && native && !ready) mapStatus = Waiting;
            if (mapEnabled && ready) PollMap();

            if (!qr && !april)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                permissionRequested = false;
#endif
                StopDetector(Off);
            }
            else if (!ready) StopDetector(pending);
            else if (loading != null || XvSpatialMapManager.HasPendingOperation)
                StopDetector("Waiting for map operation");
            else if (!CameraAllowed()) StopDetector("Camera permission required");
            else UpdateDetector(qr ? RecognizerMode.RGB_QRCode :
                    owner.aprilTagFisheye ? RecognizerMode.FishEye_Apriltag : RecognizerMode.RGB_Apriltag,
                qr ? owner.qrWidthMeters : owner.aprilTagWidthMeters);
        }

        static bool CameraAllowed()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string camera = UnityEngine.Android.Permission.Camera;
            if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(camera))
            {
                permissionRequested = false;
                return true;
            }
            if (!permissionRequested)
            {
                permissionRequested = true;
                UnityEngine.Android.Permission.RequestUserPermission(camera);
            }
#endif
            return false;
        }

        public string Status(G2Feature feature)
        {
            switch (feature)
            {
                case G2Feature.QrCode: return qr ? detectorStatus : Off;
                case G2Feature.AprilTag: return !april ? Off : qr ? "QR Code has priority" : detectorStatus;
                case G2Feature.SpatialMap: return IsMapBusy && mapEnabled ? maps.OperationStatus : mapStatus;
                case G2Feature.StaticGesture:
                    if (!gestures) return Off;
                    if (!hands || !hands.enabled) return NativePlayer ? Waiting : Device;
                    return "Left: " + Label(LeftGesture) + " / Right: " + Label(RightGesture);
                default: return Off;
            }
        }

        static string Label(StaticGestureStatus value) =>
            value == StaticGestureStatus.UNKONOW ? "Unknown" : value.ToString();

        void UpdateHands(bool on)
        {
            if (on && !hands) hands = Create<XvStaticGestureManager>();
            if (hands && hands.enabled != on) hands.enabled = on;
            LeftGesture = on ? ReadGesture(HandType.Left) : StaticGestureStatus.UNKONOW;
            RightGesture = on ? ReadGesture(HandType.Right) : StaticGestureStatus.UNKONOW;
        }

        StaticGestureStatus ReadGesture(HandType side)
        {
            if (!XvXRInput.TryCopyNativeHand(side == HandType.Left, Array.Empty<Pose>(), out long stamp, null, out _))
                return StaticGestureStatus.UNKONOW;
            long age = Clock.GetTimestamp() - stamp;
            return age >= 0 && age <= Clock.Frequency / 5 ?
                hands.GetCurrentStaticGesture(side) : StaticGestureStatus.UNKONOW;
        }

        void StopDetector(string status)
        {
            detectorStatus = status;
            sequence = expires = 0;
            latest = default;
            requested = RecognizerMode.None;
            if (!tags || tags.RecognizerMode == RecognizerMode.None) return;
            switchAfter = Time.unscaledTime + 0.65f;
            tags.StopTagDetector();
        }

        void UpdateDetector(RecognizerMode mode, float meters)
        {
            if (!XvAprilTag.ValidSize(meters) || !XvAprilTag.Finite(owner.tagConfidence))
            {
                StopDetector("Check marker width and confidence");
                return;
            }
            if (requested != mode || width != meters)
            {
                StopDetector("Switching detector");
                if (Time.unscaledTime < switchAfter) return;
                if (!tags)
                {
                    tags = Create<XvTagRecognizerManager>();
                    tags.OnDetectedAprilTagEvent.AddListener(Receive);
                }
                requested = mode;
                width = meters;
                tags.Size = meters;
                tags.StartTagDetector(mode);
            }
            // A denied session or a native failure must not cause a retry loop.
            if (!tags || tags.RecognizerMode != mode)
            {
                expires = 0;
                detectorStatus = "Detector unavailable. Toggle to retry";
            }
            else detectorStatus = tags.IsStarting ? "Starting" :
                TryGetDetection(out _) ? "Detected" : "Searching";
        }

        public bool TryGetDetection(out G2TagObservation observation)
        {
            bool valid = owner && owner.isActiveAndEnabled && tags && tags.RecognizerMode == requested &&
                expires > Clock.GetTimestamp() && latest.Confidence >= Mathf.Clamp01(owner.tagConfidence);
            observation = valid ? latest : default;
            return valid;
        }

        void Receive(TagDetection[] batch)
        {
            if (!tags || !tags.TryGetFrameDelivery(out long frame, out double age) ||
                frame == sequence || requested == RecognizerMode.None || tags.RecognizerMode != requested) return;
            sequence = frame;
            expires = 0;
            if (batch == null || !(age >= 0 && age < 0.5)) return;
            TagDetection best = null;
            float threshold = Mathf.Clamp01(owner.tagConfidence);
            foreach (var hit in batch)
            {
                if (hit == null || !XvAprilTag.Finite(hit.confidence) || hit.confidence < threshold) continue;
                float t = hit.translation.sqrMagnitude, q = hit.quaternion.sqrMagnitude;
                if (!XvAprilTag.Finite(t) || !XvAprilTag.Finite(q) || t < 1e-8f || q < 1e-7f) continue;
                if (best == null || hit.confidence > best.confidence) best = hit;
            }
            if (best == null) return;
            latest = new G2TagObservation(requested, best);
            expires = Clock.GetTimestamp() + (long)((0.5 - age) * Clock.Frequency);
            Detected?.Invoke(latest);
        }

        void UpdateMaps(bool on)
        {
            if (!on)
            {
                mapStatus = Off;
                if (!mapEnabled) return;
                mapEnabled = false;
                XvSpatialMapManager.onMapSaveCompleteEvent.RemoveListener(Saved);
                XvSpatialMapManager.onMapLoadCompleteEvent.RemoveListener(Loaded);
                saving = loading = LastLoadedMap = null;
                awaitingMatch = false;
                if (maps) maps.enabled = false;
                return;
            }
            if (!maps) maps = Create<XvSpatialMapManager>();
            if (mapEnabled) return;
            maps.enabled = mapEnabled = true;
            XvSpatialMapManager.onMapSaveCompleteEvent.AddListener(Saved);
            XvSpatialMapManager.onMapLoadCompleteEvent.AddListener(Loaded);
            mapStatus = "Ready";
        }

        static long PoseTime()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Vector3 position = default, rotation = default;
            long timestamp = 0;
            if (API.xslam_ready() && API.xslam_get_6dof(ref position, ref rotation, ref timestamp)) return timestamp;
#endif
            return 0;
        }

        bool CanRequestMap() => mapEnabled && owner && owner.isActiveAndEnabled && maps &&
            !owner.IsRequested(G2Feature.MeshScan) && !owner.IsRequested(G2Feature.PlaneDetection) &&
            !owner.Geometry.Busy && maps.isActiveAndEnabled && !maps.IsBusy && NativePlayer && SingrayG2Manager.Instance.IsSdkReady;

        /// <summary>Requests a save. Wait for MapSaved before using the resulting path.</summary>
        public bool SaveMap()
        {
            if (!CanRequestMap() || loading != null) return false;
            if (PoseTime() <= 0) { mapStatus = "Waiting for head tracking"; return false; }
            saving = maps.SaveSlamMap();
            if (!string.IsNullOrEmpty(saving)) return true;
            saving = null;
            mapStatus = maps.OperationStatus;
            return false;
        }

        void Saved(int status, int quality)
        {
            if (!mapEnabled || !maps || saving == null || maps.CompletedSavePath != saving) return;
            var path = saving;
            saving = null;
            if (!ValidMap(path)) { mapStatus = "Empty or unavailable map"; return; }
            LastSavedMap = path;
            mapStatus = $"Map file ready. Status {status}, quality {quality}";
            MapSaved?.Invoke(path);
        }

        static bool ValidMap(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                var file = new FileInfo(path);
                return file.DirectoryName == Path.GetFullPath(Application.persistentDataPath) &&
                    System.Text.RegularExpressions.Regex.IsMatch(file.Name, @"^[0-9]+_map\.bin\z") &&
                    file.Exists && file.Length > 0 && (file.Attributes & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Resets tracking. Call only after explicit confirmation with a path from MapSaved.</summary>
        public bool LoadMap(string filePath)
        {
            if (!CanRequestMap() || !ValidMap(filePath)) return false;
            StopDetector("Waiting for map operation");
            beforeReset = PoseTime();
            LastLoadedMap = null;
            awaitingMatch = false;
            loading = Path.GetFullPath(filePath);
            maps.LoadSlamMap(loading);
            if (maps.IsBusy) return true;
            loading = null;
            mapStatus = maps.OperationStatus;
            return false;
        }

        void Loaded(int quality)
        {
            if (!mapEnabled || !maps || loading == null || maps.CompletedLoadPath != loading) return;
            awaitingMatch = true;
            mapStatus = $"Loaded Q{quality}. Look around to match";
        }

        void PollMap()
        {
            if (maps.IsBusy) return;
            if (mapStatus == Waiting) mapStatus = "Ready";
            if (loading == null) return;
            if (!awaitingMatch)
            {
                loading = null;
                mapStatus = maps.OperationStatus;
                return;
            }
            if (Time.unscaledTime < nextMatch) return;
            nextMatch = Time.unscaledTime + 0.2f;
            float score = maps.LocalizationScore;
            if (maps.LocalizationPath != loading || maps.LocalizationRevision <= 0 ||
                !XvAprilTag.Finite(score) || score <= 0 || PoseTime() <= beforeReset) return;
            LastLoadedMap = loading;
            loading = null;
            awaitingMatch = false;
            mapStatus = "Match received. Verify alignment";
            MapLoaded?.Invoke(LastLoadedMap);
        }

        public void Dispose()
        {
            qr = april = gestures = false;
            UpdateHands(false);
            UpdateMaps(false);
            if (tags) tags.OnDetectedAprilTagEvent.RemoveListener(Receive);
            StopDetector(Off);
            if (host)
            {
                host.SetActive(false);
                Object.Destroy(host);
            }
            host = null;
            tags = null;
            hands = null;
            maps = null;
        }
    }
}
