using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Singray.Engine;
using Singray.NativeXR;
using UnityEngine;

namespace Singray.G2
{
    public enum G2DeviceState { Stopped, Starting, Connected, Ready, Disconnected, Paused, Simulated, Faulted }

    /// <summary>Read-only main-thread health and frame telemetry. Never acquires a capture lease.</summary>
    public sealed class G2DeviceDiagnostics
    {
        public const string SdkVersion = "0.1.0-preview.32";
        [Serializable]
        sealed class Channel
        {
            public string source, activity = "No frames";
            public int width, height;
            public float framesPerSecond;
            public long frames;
            float start, last;
            int count;
            double stamp;

            public Channel(string name) { source = name; }
            public void Observe(int w, int h, double timestamp, float now)
            {
                if (w < 1 || h < 1 || !(timestamp > 0) || double.IsInfinity(timestamp)) return;
                // Repeated delivery of a frozen frame must never make a stale stream look live.
                bool resized = width != w || height != h;
                if (frames > 0 && !resized && stamp == timestamp) return;
                bool reset = frames == 0 || resized || timestamp < stamp || now - last >= 1.5f;
                if (reset)
                {
                    start = now;
                    count = 0;
                    framesPerSecond = 0;
                }
                else ++count;
                stamp = timestamp;
                last = now;
                width = w;
                height = h;
                ++frames;
                if (now - start >= .8f && count > 0)
                {
                    framesPerSecond = count / (now - start);
                    start = now;
                    count = 0;
                }
            }

            public string Describe(bool ready, float now)
            {
                if (frames == 0) return source + "   /   No frames";
                bool live = ready && now - last < 1.5f;
                activity = live ? "Recent" : "Last seen";
                string fps = framesPerSecond > 0 ? framesPerSecond.ToString("F1", CultureInfo.InvariantCulture) + " fps" : "short sample";
                return $"{source}   {width} x {height}   {fps}   /   {activity}";
            }
        }

        [Serializable]
        sealed class Snapshot
        {
            public string utc, sdk, app, model, firmware, state, calibration, lastError;
            public bool simulation, headTracked, leftTracked, rightTracked;
            public string[] requested, recentEvents;
            public Channel[] streams;
        }

        readonly G2SdkManager owner;
        readonly Queue<string> history = new Queue<string>();
        readonly Channel[] channels = {
            new Channel("RGB"), new Channel("ToF Depth"), new Channel("ToF IR"),
            new Channel("Fisheye 0"), new Channel("Fisheye 1"), new Channel("Fisheye 2"), new Channel("Fisheye 3")
        };
        SingrayG2Manager feed;
        G2SceneSettings settings;
        G2MrtkInputBridge bridge;
#if UNITY_ANDROID && !UNITY_EDITOR
        XvXRManager xr;
        float trackingChange;
#endif
        float nextProbe, started, nextSnapshot, nextBind;
        bool present, listening;
#if UNITY_ANDROID && !UNITY_EDITOR
        bool seen, firmwareChecked;
#endif
        bool errorDispatch;
        string firmware = "Unavailable", pendingError;
        string[] lines = Array.Empty<string>();
        public G2DeviceState State { get; private set; }
        public string Status { get; private set; } = "Stopped";
        public string LastError { get; private set; } = "None";
        public string[] Lines { get { Refresh(false); return lines; } }
        public string Json { get { Refresh(true); return JsonUtility.ToJson(snapshot, true); } }
        Snapshot snapshot;

        internal G2DeviceDiagnostics(G2SdkManager owner) { this.owner = owner; }

        bool Observing => owner.IsRequested(G2Feature.DeviceDiagnostics) ||
            (owner.HasSpatialPanel && (!settings || settings.Allows(G2Feature.DeviceDiagnostics)));

        internal void Start()
        {
            settings = owner.GetComponent<G2SceneSettings>();
            nextBind = nextSnapshot = nextProbe = 0;
            started = Time.realtimeSinceStartup;
            present = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            trackingChange = 0;
            firmwareChecked = seen = false;
#endif
            firmware = "Unavailable";
            LastError = "None";
            history.Clear();
            for (int i = 0; i < channels.Length; i++) channels[i] = new Channel(channels[i].source);
            Application.logMessageReceived += OnLog;
            Set(G2DeviceState.Starting);
        }

        void Remember(string message)
        {
            if (history.Count == 20) history.Dequeue();
            history.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " UTC   " + message);
        }

        // Do not include arbitrary log text, payloads, paths, network addresses or typed input.
        void OnLog(string message, string trace, LogType type)
        {
            if (errorDispatch || string.IsNullOrEmpty(message) ||
                (type != LogType.Error && type != LogType.Exception && type != LogType.Assert)) return;
            if (!message.StartsWith("[G2", StringComparison.Ordinal) &&
                (string.IsNullOrEmpty(trace) || (!trace.Contains("Singray.") && !trace.Contains("SiNGRAY/")))) return;
            string area = message.StartsWith("[G2-XR", StringComparison.Ordinal) ? "XR" :
                message.Contains("Camera") ? "Camera" : message.Contains("scan") ? "Scan" : "G2";
            pendingError = area + " " + type + " / check the Unity log";
        }

        internal void Error(string message)
        {
            if (errorDispatch || string.IsNullOrEmpty(message)) return;
            LastError = message;
            Remember(message);
            nextSnapshot = 0;
            errorDispatch = true;
            try { owner.NotifyError(message); }
            finally { errorDispatch = false; }
        }

        void Set(G2DeviceState value)
        {
            if (State == value) return;
            bool connected = (value == G2DeviceState.Connected || value == G2DeviceState.Ready) && !present;
            bool disconnected = value == G2DeviceState.Disconnected && present;
            if (connected) present = true;
#if UNITY_ANDROID && !UNITY_EDITOR
            seen |= connected;
#endif
            if (disconnected || value == G2DeviceState.Stopped)
            {
                present = false;
#if UNITY_ANDROID && !UNITY_EDITOR
                firmwareChecked = false;
#endif
                firmware = "Unavailable";
            }
            State = value;
            Status = value == G2DeviceState.Simulated ? "Editor simulation" : value.ToString();
            nextSnapshot = 0;
            Remember(Status);
            owner.NotifyState(value, connected, disconnected);
        }

        void Unbind()
        {
            if (feed && listening) feed.CameraFrameArrived -= Frame;
            feed = null;
            listening = false;
        }

        internal void Suspend(bool pause)
        {
            Unbind();
            nextBind = nextProbe = 0;
            started = Time.realtimeSinceStartup;
            Set(pause ? G2DeviceState.Paused : G2DeviceState.Starting);
        }

        internal void Stop()
        {
            Application.logMessageReceived -= OnLog;
            pendingError = null;
            Unbind();
            Set(G2DeviceState.Stopped);
        }

        internal void Tick()
        {
            if (pendingError != null)
            {
                var message = pendingError;
                pendingError = null;
                Error(message);
            }
            if (!owner || !owner.isActiveAndEnabled || State == G2DeviceState.Paused || State == G2DeviceState.Stopped) return;
            float now = Time.realtimeSinceStartup;
            if (now >= nextBind)
            {
                nextBind = now + .25f;
                if (owner.ObserveFrames || Observing)
                {
                    if (!feed)
                    {
                        // Observe only an existing sensor backend. Do not start native hardware on behalf of diagnostics.
                        feed = UnityEngine.Object.FindObjectOfType<SingrayG2Manager>();
                        listening = false;
                    }
                    if (feed && !listening)
                    {
                        feed.CameraFrameArrived += Frame;
                        listening = true;
                    }
                    if (!bridge) bridge = UnityEngine.Object.FindObjectOfType<G2MrtkInputBridge>();
                }
                else if (listening) Unbind();
            }
            if (now < nextProbe) return;
            nextProbe = now + .25f;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (!xr) xr = UnityEngine.Object.FindObjectOfType<XvXRManager>();
                var device = xr ? xr.GetDevice() : null;
                bool attached = device != null && device.isConnected;
                bool ready = attached && API.xslam_ready();
                // Mesh and plane registration may briefly restart SLAM. Let the scanner
                // finish its own transition before declaring the whole device lost.
                if (!ready && State == G2DeviceState.Ready &&
                    (owner.Geometry.Busy || owner.Spatial.MapTransition ||
                     G2PlaneScanner.Changing || Singray.Foundation.XvSpatialMeshManager.TransitionPending))
                {
                    if (trackingChange <= 0) trackingChange = now;
                    if (now - trackingChange < 6) return;
                }
                trackingChange = 0;
                if (!attached)
                    Set(seen || now - started >= 8 ? G2DeviceState.Disconnected : G2DeviceState.Starting);
                else Set(ready ? G2DeviceState.Ready : G2DeviceState.Connected);
                if (owner && State == G2DeviceState.Ready && !firmwareChecked && Observing &&
                    !G2PlaneScanner.Changing && !Singray.Foundation.XvSpatialMeshManager.TransitionPending)
                {
                    firmwareChecked = true;
                    try
                    {
                        // The supplier version API accepts a 512-byte output buffer.
                        byte[] bytes = new byte[512];
                        API.xslam_read_device_version(ref bytes[0]);
                        int end = Array.IndexOf(bytes, (byte)0);
                        if (end > 0 && end <= 96)
                        {
                            string version = Encoding.UTF8.GetString(bytes, 0, end).Trim();
                            if (version.Length > 0 && !Array.Exists(version.ToCharArray(), char.IsControl))
                                firmware = version;
                        }
                    }
                    catch (Exception e) { Error("Firmware read / " + e.GetType().Name); }
                }
            }
            catch (Exception e)
            {
                if (State != G2DeviceState.Faulted) Error("Connection check / " + e.GetType().Name);
                Set(G2DeviceState.Faulted);
                nextProbe = now + 2;
            }
#else
            Set(G2DeviceState.Simulated);
#endif
        }

        void Frame(SingrayG2SensorStream stream, SingrayG2CameraFrame frame)
        {
            if (!owner || !owner.IsReady || !frame.Texture) return;
            int i = (int)stream;
            if (i >= 0 && i < 3) channels[i].Observe(frame.Width, frame.Height, frame.Timestamp, Time.realtimeSinceStartup);
            if (State == G2DeviceState.Simulated && i >= 3 && i <= 4)
                channels[i].Observe(frame.Width, frame.Height, frame.Timestamp, Time.realtimeSinceStartup);
            owner.NotifyFrame(stream, frame);
        }

        internal void RecordFisheye(G2FisheyeChannel reader)
        {
            if (!Observing || reader == null || !reader.Texture || (uint)reader.Index >= 4) return;
            channels[3 + reader.Index].Observe(reader.Texture.width, reader.Texture.height, reader.Timestamp, Time.realtimeSinceStartup);
        }

        static string Tracking(bool tracked) => tracked ? "Tracked" : "No tracking";
        void Refresh(bool force)
        {
            if (!force && snapshot != null && Time.realtimeSinceStartup < nextSnapshot) return;
            nextSnapshot = Time.realtimeSinceStartup + .5f;
            bool simulated = Application.isEditor || State == G2DeviceState.Simulated;
            bool active = owner && owner.IsReady && bridge && bridge.isActiveAndEnabled;
            var features = new List<string>();
            if (owner)
                foreach (G2Feature f in Enum.GetValues(typeof(G2Feature)))
                    if (owner.IsRequested(f)) features.Add(f.ToString());
            snapshot = new Snapshot {
                utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                sdk = SdkVersion, app = Application.version,
                model = simulated ? "G2 simulator" : "G2 / " + SystemInfo.deviceModel,
                state = State.ToString(), simulation = simulated, firmware = firmware,
                headTracked = active && bridge.HeadTracked, leftTracked = active && bridge.LeftTracked,
                rightTracked = active && bridge.RightTracked, lastError = LastError,
                calibration = owner ? owner.Calibration?.Status : "Unavailable",
                streams = channels, requested = features.ToArray(), recentEvents = history.ToArray()
            };
            var rows = new List<string> {
                "SDK   " + SdkVersion + "   /   App   " + snapshot.app,
                "Device   " + snapshot.model,
                "Firmware   " + firmware,
                "Connection   " + State,
                "SLAM   " + (simulated ? "Simulation" : Tracking(snapshot.headTracked)),
                "Left   " + Tracking(snapshot.leftTracked) + "   /   Right   " + Tracking(snapshot.rightTracked),
                "Calibration   " + snapshot.calibration, "Last error   " + LastError
            };
            foreach (var channel in channels) rows.Add(channel.Describe(owner && owner.IsReady, Time.realtimeSinceStartup));
            rows.Add("Requests   " + (features.Count == 0 ? "None" : string.Join(", ", features)));
            if (owner && owner.HasPanel) rows.Add("Sample panels own their sensor sessions.");
            lines = rows.ToArray();
        }

        /// <summary>Save only the bounded SDK report. Never include images, raw logs or calibration values.</summary>
        public bool TryExport(out string path)
        {
            path = null;
            string temporary = null;
            try
            {
#if UNITY_EDITOR
                string root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "G2Exports");
#else
                string root = Application.persistentDataPath;
#endif
                if (string.IsNullOrEmpty(root)) throw new IOException();
                string folder = Path.Combine(root, "G2", "Diagnostics");
                Directory.CreateDirectory(folder);
                string name = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                string output = Path.Combine(folder, "Device-" + name + "-" + Guid.NewGuid().ToString("N") + ".json");
                temporary = output + ".tmp";
                File.WriteAllText(temporary, Json);
                File.Move(temporary, output);
                path = output;
                Status = "Saved to G2/Diagnostics";
                return true;
            }
            catch (Exception e)
            {
                if (temporary != null) try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                Status = "Export failed / " + e.GetType().Name;
                Error(Status);
                return false;
            }
        }
    }
}
