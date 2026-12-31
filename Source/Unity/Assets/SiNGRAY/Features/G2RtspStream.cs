using System;
using System.Net;
using UnityEngine;

namespace Singray.G2
{
    public enum G2RtspSource { Rgb, MrCapture, External }

    /// <summary>Video-only RTSP server for an SDK camera or a caller-owned Unity texture.</summary>
    [DisallowMultipleComponent, AddComponentMenu("SiNGRAY/G2 RTSP Stream")]
    public sealed class G2RtspStream : MonoBehaviour
    {
        [Tooltip("Use 0.0.0.0 for the device LAN or 127.0.0.1 for local validation.")]
        public string bindAddress = "0.0.0.0";
        public const int DefaultPort = 8555;
        [Range(1,65535)] public int port = DefaultPort;
        [Tooltip("If the preferred port is busy, try up to nine higher ports. Read Url after starting.")]
        public bool allowPortFallback = true;
        [Range(1,15)] public int frameRate = 8;
        [Range(1,99)] public int quality = 65;
        public bool startOnEnable;
        [Tooltip("External borrows frames submitted with SetFrame. RGB and MR acquire one shared SDK feature request.")]
        public G2RtspSource source = G2RtspSource.Rgb;

        public bool IsRunning => server != null && server.IsRunning;
        /// <summary>The active TCP port, or zero when stopped. The configured port stays unchanged.</summary>
        public int BoundPort => server?.BoundPort ?? 0;
        public int ReceiverCount => server?.ReceiverCount ?? 0;
        public long SentFrames => server?.SentFrames ?? 0;
        public string Url
        {
            get
            {
                if (server == null)
                    return "rtsp://" + (bindAddress == "0.0.0.0" ? "<device-ip>" : bindAddress) + ":" + port + G2RtspServer.Path;
                string url = server.Url;
#if UNITY_ANDROID && !UNITY_EDITOR
                if (wlanAddress != null) return url.Replace("<device-ip>", wlanAddress);
#endif
                return url;
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        string wlanAddress;

        // Some IL2CPP builds cannot enumerate managed network interfaces. Query the G2 WLAN once per start.
        static string FindWlanAddress()
        {
            try
            {
                using (var type = new AndroidJavaClass("java.net.NetworkInterface"))
                using (var wlan = type.CallStatic<AndroidJavaObject>("getByName", "wlan0"))
                {
                    if (wlan == null) return null;
                    using (var addresses = wlan.Call<AndroidJavaObject>("getInetAddresses"))
                    {
                        while (addresses.Call<bool>("hasMoreElements"))
                        {
                            using (var ip = addresses.Call<AndroidJavaObject>("nextElement"))
                            {
                                string value = ip.Call<string>("getHostAddress");
                                if (IPAddress.TryParse(value, out var parsed) &&
                                    parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                                    !ip.Call<bool>("isLinkLocalAddress") && !IPAddress.IsLoopback(parsed))
                                    return value;
                            }
                        }
                    }
                }
            }
            catch (Exception) { /* The listener can still report the address used by a remote player. */ }
            return null;
        }
#endif
        public string Status
        {
            get
            {
                if (!IsRunning) return server?.Error ?? lastStatus;
                if (!sourceReady) return "Waiting for frames";
                if (ReceiverCount == 0) return "Waiting for receiver";
                return SentFrames == 0 ? "Preparing video" : "Sending";
            }
        }

        G2RtspServer server;
        G2FeatureModule request;
        G2SdkManager manager;
        G2RtspSource activeSource;
        G2Feature activeFeature;
        Texture external;
        Rect externalUv;
        RenderTexture surface;
        Texture2D readback;
        float submittedAt, nextCapture;
        bool sourceReady, paused;
        string lastStatus = "Stopped";

        void OnEnable() { if (startOnEnable) StartStreaming(); }
        void OnDisable() => StopStreaming();
        void OnApplicationQuit() => StopStreaming();
        void OnApplicationPause(bool value)
        {
            paused = value;
            if (value) StopStreaming();
        }

        /// <summary>Start listening on the configured IPv4 endpoint. Call from the Unity main thread.</summary>
        public bool StartStreaming()
        {
            if (IsRunning) return true;
            StopStreaming();
            if (!Application.isPlaying || !isActiveAndEnabled || paused)
            {
                lastStatus = "Enable the stream in Play Mode";
                return false;
            }
            try
            {
                var settings = GetComponent<G2SceneSettings>();
                if (settings && !settings.rtsp) throw new InvalidOperationException("RTSP is disabled in G2 Scene Settings.");
                if (!IPAddress.TryParse(bindAddress, out var address)) throw new ArgumentException("Invalid IPv4 bind address.");
                activeSource = source;
                if (activeSource != G2RtspSource.External)
                {
                    manager = GetComponent<G2SdkManager>();
                    if (!manager) manager = G2SdkManager.Active;
                    if (!manager || manager != G2SdkManager.Active || manager.gameObject.scene != gameObject.scene)
                        throw new InvalidOperationException("Add an active G2 SDK Manager in this scene.");
                    if (manager.HasPanel) throw new InvalidOperationException("Use External for a sensor viewer scene.");
                    if (manager.IsRequested(G2Feature.QrCode) || manager.IsRequested(G2Feature.AprilTag))
                        throw new InvalidOperationException("A tag detector is using the camera.");
                    activeFeature = activeSource == G2RtspSource.Rgb ? G2Feature.Rgb : G2Feature.MrCapture;
                }
                server = G2RtspServer.Bind(address, port, allowPortFallback);
                if (activeSource != G2RtspSource.External)
                    request = G2FeatureModule.CreateRequest(transform, activeFeature);
                nextCapture = 0;
#if UNITY_ANDROID && !UNITY_EDITOR
                wlanAddress = address.Equals(IPAddress.Any) ? FindWlanAddress() : null;
#endif
                if (BoundPort != port)
                    Debug.Log("[G2-RTSP] Preferred port busy: " + port + ". Using " + BoundPort + ".", this);
                Debug.Log("[G2-RTSP] Listening on port " + BoundPort + " (" + activeSource + "). " + Url, this);
                return true;
            }
            catch (Exception e)
            {
                StopStreaming();
                lastStatus = e.Message;
                Debug.LogWarning("[G2-RTSP] " + lastStatus, this);
                return false;
            }
        }

        /// <summary>Submit a borrowed, fresh External frame with its preview UV mapping, or null when the source stops.</summary>
        public void SetFrame(Texture texture, Rect uv)
        {
            if (!IsRunning || activeSource != G2RtspSource.External) return;
            external = texture;
            externalUv = uv;
            submittedAt = Time.realtimeSinceStartup;
            sourceReady = texture;
        }

        void LateUpdate()
        {
            if (server == null) return;
            if (!server.IsRunning)
            {
                string error = server.Error;
                StopStreaming();
                lastStatus = error ?? "Stopped";
                return;
            }
            float now = Time.realtimeSinceStartup;
            Texture texture;
            Rect uv;
            if (activeSource == G2RtspSource.External)
            {
                texture = now - submittedAt <= 1.5f ? external : null;
                uv = externalUv;
            }
            else
            {
                texture = manager && manager == G2SdkManager.Active ? manager.Cameras?.GetTexture(activeFeature) : null;
                uv = G2CameraFeatures.PreviewUv(activeFeature);
            }
            sourceReady = texture && texture.width > 0 && texture.height > 0;
            if (!sourceReady || now < nextCapture || !server.ReadyForFrame) return;
            nextCapture = now + 1f / Mathf.Clamp(frameRate,1,15);
            try
            {
                // Only texture work touches the Unity thread. Encoding and all socket IO run on workers.
                float scale = Mathf.Min(1f,640f / Mathf.Max(texture.width,texture.height));
                int width = Mathf.Max(16,Mathf.RoundToInt(texture.width * scale / 16f) * 16);
                int height = Mathf.Max(16,Mathf.RoundToInt(texture.height * scale / 16f) * 16);
                if (!surface || width != surface.width || height != surface.height)
                {
                    ReleaseTargets();
                    surface = new RenderTexture(width,height,0,RenderTextureFormat.ARGB32) { name = "G2 RTSP downsample", hideFlags = HideFlags.DontSave };
                    if (!surface.Create()) throw new InvalidOperationException("Could not create the RTSP render target.");
                    readback = new Texture2D(width,height,TextureFormat.RGB24,false) { name = "G2 RTSP RGB24", hideFlags = HideFlags.DontSave };
                }
                var previous = RenderTexture.active;
                try
                {
                    Graphics.Blit(texture,surface,uv.size,uv.position);
                    RenderTexture.active = surface;
                    readback.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    server.Submit(readback.GetRawTextureData<byte>().ToArray(),width,height,Mathf.Clamp(quality,1,99));
                }
                finally { RenderTexture.active = previous; }
            }
            catch (Exception e)
            {
                StopStreaming();
                lastStatus = e.Message;
                Debug.LogWarning("[G2-RTSP] " + lastStatus, this);
            }
        }

        void ReleaseTargets()
        {
            if (surface) { surface.Release(); Destroy(surface); surface = null; }
            if (readback) { Destroy(readback); readback = null; }
        }

        /// <summary>Close client sockets and release only this component's camera request.</summary>
        public void StopStreaming()
        {
            var active = server;
            server = null;
            active?.Dispose();
            if (request)
            {
                request.gameObject.SetActive(false);
                Destroy(request.gameObject);
                request = null;
            }
            ReleaseTargets();
            external = null;
            manager = null;
            sourceReady = false;
            lastStatus = "Stopped";
        }
    }
}
