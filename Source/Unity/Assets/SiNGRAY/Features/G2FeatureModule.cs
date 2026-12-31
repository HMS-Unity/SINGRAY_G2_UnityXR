using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Singray.G2
{
    /// <summary>Requests one service for the lifetime of this component. Multiple consumers share the scene manager.</summary>
    [DisallowMultipleComponent, AddComponentMenu("SiNGRAY/G2 Feature Module")]
    public sealed class G2FeatureModule : MonoBehaviour
    {
        [SerializeField] G2Feature feature = G2Feature.Rgb;
        [SerializeField] RawImage preview;
        [SerializeField] Transform trackingOrigin;
        [SerializeField] Transform marker;
        [SerializeField] UnityEvent<string> onValue = new UnityEvent<string>();
        public G2Feature Feature => feature;

        // A temporary request shares the normal manager and never changes the serialized startup mask.
        internal static G2FeatureModule CreateRequest(Transform owner, G2Feature feature)
        {
            var request = new GameObject("G2 RTSP " + feature + " request");
            request.SetActive(false);
            request.transform.SetParent(owner, false);
            var module = request.AddComponent<G2FeatureModule>();
            module.feature = feature;
            request.SetActive(true);
            return module;
        }
        public G2SdkManager Manager { get; private set; }
        public Texture Texture => Manager && IsCamera ? Manager.Cameras.GetTexture(feature) : null;
        public string Status => Manager ? Manager.Status(feature) : "Add an active G2 SDK Manager";
        public bool IsCamera => (int)feature >= (int)G2Feature.Rgb && (int)feature <= (int)G2Feature.MrCapture;
        public bool IsDetector => feature == G2Feature.QrCode || feature == G2Feature.AprilTag;
        Texture original, assigned;
        Rect originalUv, assignedUv;
        string lastValue;
        G2Feature registered;
        bool bound;

        void OnEnable()
        {
            if (preview) { original = preview.texture; originalUv = preview.uvRect; }
            Bind();
        }

        void Bind()
        {
            if (Manager && Manager == G2SdkManager.Active && registered == feature && Manager.Contains(this)) return;
            Unbind();
            var next = G2SdkManager.Active;
            if (!next || next.gameObject.scene != gameObject.scene) return;
            Manager = next;
            registered = feature;
            Manager.Register(this, true);
            if (IsDetector) Manager.Spatial.Detected += OnTag;
            if (feature == G2Feature.SpatialMap)
            {
                Manager.Spatial.MapSaved += Send;
                Manager.Spatial.MapLoaded += Send;
            }
            if (feature == G2Feature.KeyInput)
            {
                Manager.Keys.KeyClick += Key;
                Manager.Keys.KnobRotated += Knob;
            }
        }
        void Key(Singray.InputSystem.SingrayKeyEvent key) => Send(key.Key.ToString());
        void Knob(Singray.InputSystem.SingrayKnobEvent knob) => Send("Knob " + knob.Steps);
        void Send(string result) => onValue.Invoke(result);
        void OnTag(G2TagObservation tag)
        {
            bool qr = tag.Mode == Singray.Foundation.RecognizerMode.RGB_QRCode;
            if (qr != (feature == G2Feature.QrCode)) return;
            if (marker)
            {
                var pose = tag.TrackingPose;
                var origin = trackingOrigin ? trackingOrigin : Camera.main ? Camera.main.transform.parent : null;
                marker.SetPositionAndRotation(origin ? origin.TransformPoint(pose.position) : pose.position,
                    origin ? origin.rotation * pose.rotation : pose.rotation);
            }
            Send(qr ? tag.Text : tag.Id.ToString());
        }

        // Explicit application actions only. Enabling the map prefab never saves or resets tracking.
        public void SaveMap() { if (Manager && feature == G2Feature.SpatialMap) Manager.Spatial.SaveMap(); }
        public void LoadMap(string path) { if (Manager && feature == G2Feature.SpatialMap) Manager.Spatial.LoadMap(path); }

        public void ReadCalibration(G2CalibrationKind profile)
        {
            if (Manager && feature == G2Feature.Calibration) Manager.Calibration.TryRead(profile);
        }

        public void ExportJson()
        {
            if (!Manager) return;
            if (feature == G2Feature.Calibration) Manager.Calibration.TryExport(out _);
            if (feature == G2Feature.DeviceDiagnostics) Manager.Diagnostics.TryExport(out _);
        }

        void LateUpdate()
        {
            Bind();
            if (!Manager) return;
            if (IsCamera && preview)
            {
                var texture = Texture;
                if (texture && (!bound || assigned != texture))
                {
                    assigned = texture;
                    assignedUv = G2CameraFeatures.PreviewUv(feature);
                    preview.texture = texture;
                    preview.uvRect = assignedUv;
                    bound = true;
                }
                if (!texture) Restore();
            }
            if (feature == G2Feature.Calibration || feature == G2Feature.DeviceDiagnostics)
            {
                var value = Status;
                if (lastValue != value) { lastValue = value; Send(value); }
            }
            if (feature == G2Feature.MeshScan || feature == G2Feature.PlaneDetection)
            {
                var geometry = Manager.Geometry;
                int count = feature == G2Feature.MeshScan ? geometry.Meshes.Count : geometry.Planes.Count;
                string value = Status + " / " + count;
                if (lastValue != value) { lastValue = value; Send(value); }
            }
            if (feature == G2Feature.StaticGesture)
            {
                var value = Manager.Spatial.LeftGesture + " / " + Manager.Spatial.RightGesture;
                if (lastValue != value) { lastValue = value; Send(value); }
            }
        }

        void Restore()
        {
            if (bound && preview && preview.texture == assigned)
            {
                preview.texture = original;
                if (preview.uvRect == assignedUv) preview.uvRect = originalUv;
            }
            bound = false;
            assigned = null;
        }

        void Unbind()
        {
            if (Manager)
            {
                Manager.Spatial.Detected -= OnTag;
                Manager.Spatial.MapSaved -= Send;
                Manager.Spatial.MapLoaded -= Send;
                if (Manager.Keys)
                {
                    Manager.Keys.KeyClick -= Key;
                    Manager.Keys.KnobRotated -= Knob;
                }
                Manager.Register(this, false);
            }
            Manager = null;
            lastValue = null;
            Restore();
        }
        void OnDisable() => Unbind();
    }
}
