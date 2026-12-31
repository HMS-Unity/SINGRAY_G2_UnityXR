using Singray.G2;
using Singray.InputSystem;
using UnityEngine;

namespace Singray.Samples
{
    /// <summary>Optional single-owner sensor test. Attach once in a scene with no other camera consumers.</summary>
    [RequireComponent(typeof(SingrayKeyInput)), DisallowMultipleComponent]
    public sealed class G2SensorSample : MonoBehaviour
    {
        private static readonly SingrayG2SensorStream[] Streams =
        {
            SingrayG2SensorStream.Rgb, SingrayG2SensorStream.TofDepth, SingrayG2SensorStream.TofInfrared
        };
        private SingrayKeyInput keys;
        private SingrayG2Manager manager;
        private SingrayG2SensorStream active;
        private bool requested;
        private int next;
        private int frames;
        private float deadline;

        private void OnEnable()
        {
            keys = GetComponent<SingrayKeyInput>();
            keys.KeyClick += OnClick;
            Debug.Log("[G2-SENSOR] Confirm starts or stops one sensor. No images are saved.");
        }

        private void OnClick(SingrayKeyEvent key)
        {
            Debug.Log($"[G2-SENSOR] Click {key.Key}");
            if (key.Key == SingrayKeyCode.Confirm) Toggle();
        }

        public void Toggle()
        {
            if (!isActiveAndEnabled) return;
            if (requested) { Stop(); return; }
            manager = SingrayG2Manager.Instance;
            if (!manager.IsSdkReady)
            {
                Debug.LogWarning("[G2-SENSOR] SDK is starting. Try again.");
                return;
            }
            active = Streams[next];
            if (manager.IsSensorRunning(active))
            {
                Debug.LogWarning($"[G2-SENSOR] {active} is already in use.");
                return;
            }
            frames = 0;
            deadline = Time.realtimeSinceStartup + 10f;
            manager.CameraFrameArrived += OnFrame;
            requested = true;
            try
            {
                manager.StartSensor(active);
                next = (next + 1) % Streams.Length;
                Debug.Log($"[G2-SENSOR] Requested {active} in {manager.ActiveRuntimeMode}");
            }
            catch { Stop(); throw; }
        }

        private void OnFrame(SingrayG2SensorStream stream, SingrayG2CameraFrame frame)
        {
            if (!requested || stream != active || frame.Width <= 0 || frame.Height <= 0 || !frame.Texture) return;
            if (++frames == 1)
                Debug.Log($"[G2-SENSOR] First {stream} texture {frame.Width}x{frame.Height}");
        }

        private void Update()
        {
            if (requested && Time.realtimeSinceStartup >= deadline) Stop();
        }

        public void Stop()
        {
            if (!requested) return;
            requested = false;
            if (manager)
            {
                manager.CameraFrameArrived -= OnFrame;
                manager.StopSensor(active);
            }
            Debug.Log($"[G2-SENSOR] Stopped {active}, texture callbacks={frames}");
            if (frames == 0) Debug.LogWarning("[G2-SENSOR] No valid texture received.");
        }

        private void OnApplicationPause(bool paused) { if (paused) Stop(); }
        private void OnDisable()
        {
            if (keys) keys.KeyClick -= OnClick;
            Stop();
        }
    }
}
