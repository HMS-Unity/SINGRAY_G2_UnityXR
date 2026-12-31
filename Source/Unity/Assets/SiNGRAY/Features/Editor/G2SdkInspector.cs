using Singray.G2;
using UnityEditor;
using UnityEngine;

namespace Singray.NativeXR.Editor
{
    [CustomEditor(typeof(G2SdkManager))]
    sealed class G2SdkInspector : UnityEditor.Editor
    {
        internal const string Folder = "Assets/SiNGRAY/Prefabs";
        internal const string ManagerPath = Folder + "/G2 SDK Manager.prefab";
        internal static readonly string[] Labels = { "Key Input", "Hand Tracking", "Static Gesture", "RGB",
            "ToF Depth", "ToF IR", "Fisheye", "RGBD", "Point Cloud", "MR Capture", "QR Code", "AprilTag", "Spatial Map", "Mesh Scan", "Plane Detection",
            "Calibration", "Device Diagnostics" };
        // Keep the setup hint, sample control and source reference together for each serialized feature.
        internal readonly struct Guide
        {
            internal readonly string Setup, Sample, Source, Member;
            internal Guide(string setup, string sample, string source, string member)
            {
                Setup = setup;
                Sample = sample;
                Source = "Assets/" + source + ".cs";
                Member = member;
            }
        }

        const string CameraApi = "SiNGRAY/Features/G2CameraFeatures";
        const string SpatialApi = "SiNGRAY/Features/G2SpatialFeatures";
        const string GeometryApi = "SiNGRAY/Features/G2GeometryFeatures";
        internal static Guide GetGuide(G2Feature feature)
        {
            switch (feature)
            {
                case G2Feature.KeyInput:
                    return new Guide("Expand Key Bindings for button and dial events. Test clicks in Play Mode.",
                        "Use the Keys page to compare virtual clicks with the hardware buttons and dial.",
                        "XRFoundation/Core/Input/Runtime/SingrayKeyInput", "public event Action<SingrayKeyEvent> KeyClick");
                case G2Feature.HandTracking:
                    return new Guide("Use the MRTK rig for near interaction and hand rays. Test both hands on G2.",
                        "Use the Hand page for pinch and touch. Keep a navigation input enabled.",
                        "SiNGRAY/MRTK3/Runtime/G2HandsSubsystem", "public sealed class G2HandsSubsystem");
                case G2Feature.StaticGesture:
                    return new Guide("Hand Tracking is required. Bind On Value or read LeftGesture and RightGesture on G2.",
                        "Enable Hands on the Space page and check the gesture names for both hands on G2.",
                        SpatialApi, "public StaticGestureStatus LeftGesture");
                case G2Feature.Rgb:
                    return new Guide("Choose RGB resolution. Assign a RawImage or read camera frames with TryGetFrame.",
                        "In Camera, open RGB. Stop MR and RGBD before switching resolution. Test focus on G2.",
                        CameraApi, "public bool TryGetFrame(");
                case G2Feature.TofDepth:
                    return new Guide("Assign a RawImage for depth preview. Set ToF options on the manager before starting.",
                        "In Camera, open Depth and move toward a surface. Check distance on G2.",
                        CameraApi, "public bool TryGetFrame(");
                case G2Feature.TofInfrared:
                    return new Guide("Assign a RawImage for infrared intensity or read ToF IR using TryGetFrame.",
                        "In Camera, open ToF IR to inspect the infrared image.",
                        CameraApi, "public bool TryGetFrame(");
                case G2Feature.Fisheye:
                    return new Guide("Set the fisheye channel below. Assign a RawImage or call GetTexture.",
                        "In Camera, open Fisheye to compare the available channels.",
                        CameraApi, "public Texture GetTexture(");
                case G2Feature.Rgbd:
                    return new Guide("Use original RGB pixel coordinates with TryGetRgbPixelWorldPosition. Check the return value.",
                        "Open RGBD to pick a point in Camera. In Space, QR Auto also needs QR Code.",
                        CameraApi, "public bool TryGetRgbPixelWorldPosition(");
                case G2Feature.PointCloud:
                    return new Guide("Read Points up to PointCount for 3D positions. Preview displays a 2D view.",
                        "In Camera, open Point cloud. Sharing depth can switch the source to sampled RGBD.",
                        CameraApi, "public Vector3[] Points");
                case G2Feature.MrCapture:
                    return new Guide("Assign a RawImage or use GetTexture for the composite. Check alignment on G2.",
                        "Open MR and wait for the composite before starting RTSP. Keep MR open while streaming.",
                        CameraApi, "public Texture GetTexture(");
                case G2Feature.QrCode:
                    return new Guide("Set the printed edge in meters. Assign a marker for pose or bind On Value for decoded text.",
                        "Use QR Fixed with a measured edge or enable RGBD for QR Auto. Keep all corners visible.",
                        SpatialApi, "public bool TryGetDetection(");
                case G2Feature.AprilTag:
                    return new Guide("Set the printed edge in meters. Choose fisheye on the manager. On Value returns the ID.",
                        "In Space, choose RGB tag or Fisheye tag. Match the edge size to the printed tag.",
                        SpatialApi, "public event Action<G2TagObservation> Detected");
                case G2Feature.SpatialMap:
                    return new Guide("Call SaveMap on G2 and wait for MapSaved. Confirm before LoadMap resets tracking.",
                        "Stop Mesh and Plane. Keep Map visible, look around and press Save. Tap Load twice to reset tracking and match the pin.",
                        SpatialApi, "public bool SaveMap(");
                case G2Feature.MeshScan:
                    return new Guide("Use MeshesChanged to read mesh blocks. Show scan outlines to inspect the geometry.",
                        "In Space, press Mesh and look around slowly. Press Mesh again before saving a map.",
                        GeometryApi, "public event Action MeshesChanged");
                case G2Feature.PlaneDetection:
                    return new Guide("Read Planes on PlanesChanged. Scan startup can briefly interrupt tracking on G2.",
                        "In Space, press Plane and look at a flat surface. Stop Plane before saving a map.",
                        GeometryApi, "public event Action PlanesChanged");
                case G2Feature.Calibration:
                    return new Guide("On G2, call Calibration.TryRead for a factory profile. Check the result before reading or exporting it. No 4K profile is provided.",
                        "Open Device on G2 to read a calibration profile and export its values as JSON.",
                        "SiNGRAY/Features/G2Calibration", "public bool TryRead(");
                case G2Feature.DeviceDiagnostics:
                    return new Guide("Check Diagnostics.Lines for live status. Call Diagnostics.TryExport to save a local report.",
                        "Open Device to review tracking and sensor status. Export a report while the problem is visible.",
                        "SiNGRAY/Features/G2DeviceDiagnostics", "public bool TryExport(");
                default: throw new System.ArgumentOutOfRangeException(nameof(feature));
            }
        }

        internal static void OpenApi(G2Feature feature)
        {
            var guide = GetGuide(feature);
            OpenSource(guide.Source, guide.Member);
        }

        internal static void SelectPrefab(G2Feature feature)
        {
            var path = Folder + "/G2 " + Labels[(int)feature] + ".prefab";
            var obj = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!obj) throw new System.InvalidOperationException("Restore the prefab at " + path);
            Selection.activeObject = obj;
            EditorGUIUtility.PingObject(obj);
        }

        internal static string Names(int mask)
        {
            var names = new System.Collections.Generic.List<string>();
            for (int i = 0; i < Labels.Length; ++i)
                if ((mask & (1 << i)) != 0) names.Add(Labels[i]);
            return string.Join(", ", names);
        }

        // Derive the explanation from the actual runtime policy, including dependent features.
        internal static string SelectionNotice(G2Feature feature, int before, int after)
        {
            int bit = 1 << (int)feature;
            int removed = before & ~after & ~bit;
            if (removed == 0)
                return feature == G2Feature.StaticGesture && ((after & ~before) & (1 << (int)G2Feature.HandTracking)) != 0
                    ? "Hand Tracking was enabled for Static Gesture." : null;
            if (feature == G2Feature.HandTracking) return "Static Gesture was disabled because it requires Hand Tracking.";
            const int tags = (1 << (int)G2Feature.QrCode) | (1 << (int)G2Feature.AprilTag);
            const int scans = (1 << (int)G2Feature.MeshScan) | (1 << (int)G2Feature.PlaneDetection);
            string reason = ((bit | removed) & tags) != 0
                ? "Detectors need exclusive access. Run one at a time or switch tools in All-in-One."
                : (bit & scans) != 0 && (removed & ~scans) == 0
                    ? "Mesh and Plane share a scanner. Stop one before starting the other."
                    : "Scans and depth readers share ToF. Stop one before starting the other.";
            return Labels[(int)feature] + " deselected " + Names(removed) + ". " + reason;
        }

        internal const string VideoOnly = "4K RGB has no calibration profile. Choose 720p or 1080p for calibrated pixels.";
        bool options;
        readonly System.Collections.Generic.List<G2Feature> previewChoices = new System.Collections.Generic.List<G2Feature>(7);
        string notice;
        G2Feature preview = G2Feature.Rgb;
        double next;
        public override bool RequiresConstantRepaint()
        {
            if (!Application.isPlaying || EditorApplication.timeSinceStartup < next) return false;
            next = EditorApplication.timeSinceStartup + .2;
            return true;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var manager = (G2SdkManager)target;
            var mask = serializedObject.FindProperty("startup");
            bool live = Application.isPlaying && manager == G2SdkManager.Active;
            bool camera = false, space = false;
            var scene = manager.gameObject.scene;
            var roots = scene.IsValid() && scene.isLoaded ? scene.GetRootGameObjects() : System.Array.Empty<GameObject>();
            foreach (var root in roots)
                foreach (var p in root.GetComponentsInChildren<IG2SensorPanel>(true))
                    if (p.UsesSpatialTools) space = true;
                    else camera = true;
            bool keysOnly = !camera && !space && G2SettingsProvider.IsKeySample(roots);
            bool panel = camera || space || keysOnly;
            var settings = panel ? manager.GetComponent<G2SceneSettings>() : null;
            void Row(G2Feature f, bool locked = false)
            {
                int bit = 1 << (int)f;
                bool on = (mask.intValue & bit) != 0;
                bool fromModule = live && manager.HasModule(f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(locked || fromModule))
                    {
                        bool requested = locked ? !settings || settings.Allows(f) : on || fromModule;
                        bool value = EditorGUILayout.ToggleLeft(Labels[(int)f], requested, GUILayout.MinWidth(110));
                        if (requested != value)
                        {
                            int before = mask.intValue;
                            mask.intValue = G2SdkManager.WithFeature(before, f, value);
                            notice = SelectionNotice(f, before, mask.intValue);
                        }
                    }
                    if (locked || live)
                    {
                        string text = locked ? "Sample panel" : manager.Status(f);
                        if (fromModule) text = "Prefab / " + text;
                        EditorGUILayout.LabelField(new GUIContent(text, text), EditorStyles.miniLabel,
                            GUILayout.MinWidth(75), GUILayout.MaxWidth(180));
                    }
                }
            }
            void Heading(string title)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            }
            if (!Application.isPlaying && GUILayout.Button("G2 Settings")) G2StandardSceneWindow.ShowWindow();
            if (!string.IsNullOrEmpty(notice)) EditorGUILayout.HelpBox(notice, MessageType.Info);
            Heading("Input");
            Row(G2Feature.KeyInput);
            Row(G2Feature.HandTracking);
            if (space || !panel) Row(G2Feature.StaticGesture, panel);
            if (live && manager.Keys && manager.Keys.enabled)
            {
                EditorGUILayout.LabelField("Last event", manager.LastInput);
                if (manager.Keys.IsSimulation)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Confirm")) manager.Keys.SimulateKeyClick(Singray.InputSystem.SingrayKeyCode.Confirm);
                        if (GUILayout.Button("Back")) manager.Keys.SimulateKeyClick(Singray.InputSystem.SingrayKeyCode.Back);
                        if (GUILayout.Button("Knob -")) manager.Keys.SimulateKnob(-1);
                        if (GUILayout.Button("Knob +")) manager.Keys.SimulateKnob(1);
                    }
                }
            }
            if (camera || !panel)
            {
                Heading("Cameras");
                DrawRgbLinks(camera);
                for (int i = (int)G2Feature.Rgb; i <= (int)G2Feature.MrCapture; ++i) Row((G2Feature)i, panel);
            }
            else if (space) Row(G2Feature.Rgbd, true);
            if (!panel)
            {
                options = EditorGUILayout.Foldout(options, "Camera settings", true);
                if (options)
                {
                    var property = serializedObject.FindProperty("cameraOptions");
                    var end = property.GetEndProperty();
                    if (property.NextVisible(true))
                        do
                        {
                            if (SerializedProperty.EqualContents(property, end)) break;
                            EditorGUILayout.PropertyField(property, true);
                        } while (property.NextVisible(false));
                    if (manager.cameraOptions?.resolution == G2RgbSize.UHD4K)
                        EditorGUILayout.HelpBox(VideoOnly, MessageType.Info);
                }
                if (live)
                {
                    previewChoices.Clear();
                    for (int i = (int)G2Feature.Rgb; i <= (int)G2Feature.MrCapture; ++i)
                        if (manager.Cameras.GetTexture((G2Feature)i)) previewChoices.Add((G2Feature)i);
                    if (previewChoices.Count != 0 && !previewChoices.Contains(preview)) preview = previewChoices[0];
                    int columns = Mathf.Clamp((int)((EditorGUIUtility.currentViewWidth - 42f) / 93f), 1, 4);
                    for (int row = 0; row < previewChoices.Count; row += columns)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        for (int i = row; i < Mathf.Min(previewChoices.Count, row + columns); ++i)
                        {
                            var f = previewChoices[i];
                            if (GUILayout.Toggle(preview == f, Labels[(int)f], "Button", GUILayout.MaxWidth(106))) preview = f;
                        }
                    }
                    DrawTexture(manager.Cameras.GetTexture(preview), preview);
                }
            }
            if (space || !panel)
            {
                Heading("Spatial");
                Row(G2Feature.QrCode, panel);
                if (!panel)
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("qrWidthMeters"), new GUIContent("QR width (m)"));
                Row(G2Feature.AprilTag, panel);
                if (!panel)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("aprilTagWidthMeters"), new GUIContent("Tag width (m)"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("aprilTagFisheye"), new GUIContent("Use fisheye"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("tagConfidence"), new GUIContent("Min confidence"));
                }
                Row(G2Feature.SpatialMap, space);
                Row(G2Feature.MeshScan, panel);
                Row(G2Feature.PlaneDetection, panel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("showGeometry"), new GUIContent("Show scan lines"));
            }
            if (!panel || (camera && space))
            {
                Heading("Device");
                Row(G2Feature.Calibration, panel);
                Row(G2Feature.DeviceDiagnostics, panel);
            }
            if (panel) EditorGUILayout.HelpBox("Use the sample panel for reserved features. Open Hand or a project scene for standalone controls.", MessageType.Info);
            else EditorGUILayout.HelpBox("Scans take turns with other depth readers. Disable a prefab to release its request.", MessageType.None);
            serializedObject.ApplyModifiedProperties();
            if (GUILayout.Button("Show feature prefabs")) ShowFolder();
        }
        const string FrameApi = "Assets/SiNGRAY/Features/G2CameraFeatures.cs";
        const string Viewer = "Assets/SiNGRAY/Samples/G2CameraViewer.cs";
        const string ViewerMenu = "SiNGRAY/Camera Data/Open Viewer Frame Handler";

        internal static void DrawRgbLinks(bool inViewer)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("RGB frame API")) OpenRgbApi();
                if (inViewer && ViewerIsInstalled() && GUILayout.Button("Viewer frame handler"))
                    OpenViewerHandler();
            }
        }

        [MenuItem("SiNGRAY/Camera Data/Open RGB Frame API", false, 40)]
        static void OpenRgbApi() => OpenSource(FrameApi, "public bool TryGetFrame(");

        [MenuItem(ViewerMenu, false, 41)]
        static void OpenViewerHandler() => OpenSource(Viewer, "private void OnFrame(");

        [MenuItem(ViewerMenu, true)]
        static bool ViewerIsInstalled() => System.IO.File.Exists(Viewer);

        [MenuItem("SiNGRAY/Camera Data/Select RGB Prefab", false, 42)]
        static void SelectRgbPrefab()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/G2 RGB.prefab");
            if (!prefab) return;
            EditorUtility.FocusProjectWindow();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
        }

        internal static void OpenSource(string path, string method)
        {
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            if (!script) return;
            var lines = System.IO.File.ReadAllLines(path);
            int line = System.Array.FindIndex(lines, value => value.TrimStart().StartsWith(method, System.StringComparison.Ordinal));
            AssetDatabase.OpenAsset(script, line < 0 ? 1 : line + 1);
        }

        internal static void DrawTexture(Texture texture, G2Feature feature)
        {
            if (!texture || texture.width <= 0 || texture.height <= 0) return;
            // Bound the allocated row as well as the image on wide settings panes.
            const float limit = 150f;
            float aspect = (float)texture.width / texture.height;
            float width = Mathf.Min(320f, limit * aspect);
            float height = width / aspect;
            var slot = GUILayoutUtility.GetRect(1f, width, height, height, GUILayout.ExpandWidth(false));
            if (Event.current.type != EventType.Repaint || slot.width < 1f) return;
            width = Mathf.Min(width, slot.width);
            var rect = new Rect(slot.x, slot.y, width, width / aspect);
            GUI.DrawTextureWithTexCoords(rect, texture, G2CameraFeatures.PreviewUv(feature), false);
        }

        [MenuItem("SiNGRAY/Feature Prefabs", false, 5)]
        static void ShowFolder()
        {
            var folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(Folder);
            EditorUtility.FocusProjectWindow();
            Selection.activeObject = folder;
            EditorGUIUtility.PingObject(folder);
        }
    }

    [CustomEditor(typeof(G2FeatureModule))]
    sealed class G2ModuleInspector : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var m = (G2FeatureModule)target;
            using (new EditorGUI.DisabledScope(Application.isPlaying))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("feature"));
            if (!Application.isPlaying && (uint)m.Feature < (uint)G2SdkInspector.Labels.Length)
            {
                var guide = G2SdkInspector.GetGuide(m.Feature);
                EditorGUILayout.LabelField(guide.Setup, EditorStyles.wordWrappedLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("G2 Settings")) G2StandardSceneWindow.ShowWindow();
                    if (GUILayout.Button("Open API")) G2SdkInspector.OpenApi(m.Feature);
                }
            }
            if (m.IsCamera) EditorGUILayout.PropertyField(serializedObject.FindProperty("preview"), new GUIContent("Preview (optional)"));
            if (m.Feature == G2Feature.Rgb) G2SdkInspector.DrawRgbLinks(false);
            if (m.IsDetector)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("trackingOrigin"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("marker"));
            }
            if (!m.IsCamera && m.Feature != G2Feature.HandTracking)
                EditorGUILayout.PropertyField(serializedObject.FindProperty("onValue"));
            if (Application.isPlaying)
            {
                EditorGUILayout.LabelField(m.Status, EditorStyles.wordWrappedLabel);
                if (m.IsCamera) G2SdkInspector.DrawTexture(m.Texture, m.Feature);
            }
            if (GUILayout.Button("Select SDK Manager")) G2ManagerSetup.Select();
            serializedObject.ApplyModifiedProperties();
        }
    }
}
