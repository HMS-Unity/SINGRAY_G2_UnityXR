using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Singray.G2;
using Singray.InputSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace Singray.NativeXR.Editor
{
    internal sealed class G2SettingsProvider : SettingsProvider
    {
        internal const string Location = "Project/XR Plug-in Management/SiNGRAY G2";
        const string Edit = "Apply G2 scene settings";
        static readonly string[] Pages = { "Keys", "Hand", "Camera", "Space", "Device" };
        static readonly string[] BasicPages = { "Keys", "Hand", "Camera", "Space" };
        static bool HasDevice(G2Preferences p) => p.Has(G2Feature.Calibration) || p.Has(G2Feature.DeviceDiagnostics);
        static readonly Type KeyPanel = typeof(G2SdkManager).Assembly.GetType("Singray.Samples.G2KeyPanel");
        internal static bool IsKeySample(GameObject[] roots) =>
            KeyPanel != null && roots.Any(root => root.GetComponentInChildren(KeyPanel, true) != null);
        static readonly string[] Events = { "onConfirmClick", "onBackClick", "onVolumeUpClick", "onVolumeDownClick",
            "onKnobButtonClick", "onAdjustmentClick", "onKnobRotated", "onKeyDown", "onKeyUp", "onKeyClick", "onKeyCancelled" };

        [SettingsProvider]
        public static SettingsProvider Create() => new G2SettingsProvider();

        G2SettingsProvider() : base(Location, SettingsScope.Project)
        {
            keywords = new HashSet<string>(G2SdkInspector.Labels) { "SiNGRAY", "G2", "Android", "RTSP", "MRTK", "IMU" };
        }

        internal sealed class Target
        {
            internal Scene scene;
            internal G2SdkManager manager;
            internal G2StandardSceneWindow.SceneFeatures standard;
            internal G2Preferences current;
            internal bool camera, space, keysOnly;
            internal bool Panel => camera || space || keysOnly;
            internal bool Stream => camera || !Panel;
            internal int fixedOn, fixedOff;
            internal readonly G2FeatureModule[] modules = new G2FeatureModule[G2SdkInspector.Labels.Length];
            internal G2FeatureModule Module(int i) => standard == null ? modules[i] :
                standard.Owned[i] ? standard.Owned[i] : standard.External[i];

            // Show only changes owned by this page. Bindings are edited directly on the components.
            internal List<string> Changes(G2Preferences proposed)
            {
                var rows = new List<string>();
                if (!manager) return rows;
                if (!Panel && standard == null) rows.Add("Create G2 Features for startup requests.");
                for (int i = 0; i < G2SdkInspector.Labels.Length; ++i)
                {
                    if (!Supports(i) || ((fixedOn | fixedOff) & (1 << i)) != 0) continue;
                    var feature = (G2Feature)i;
                    bool enable = proposed.Has(feature);
                    bool needsPrefab = !Panel && enable && !Module(i);
                    if (enable == current.Has(feature) && !needsPrefab) continue;
                    string action = Panel ? (enable ? "Allow" : "Disable") :
                        needsPrefab ? "Add prefab" : enable ? "Enable" : "Disable";
                    rows.Add(action + "   " + G2SdkInspector.Labels[i]);
                }
                if (camera && space && proposed.page != current.page) rows.Add("Start page   " + ((uint)proposed.page < (uint)Pages.Length ? Pages[proposed.page] : "Invalid"));
                if (camera && proposed.imu != current.imu) rows.Add(proposed.imu ? "Allow IMU" : "Disable IMU");
                if (Stream && current.resolution != proposed.resolution) rows.Add("RGB resolution   " + proposed.resolution);
                if (!Panel && current.fisheye != proposed.fisheye) rows.Add("Fisheye channel   " + proposed.fisheye);
                if (space || !Panel)
                {
                    if (current.qr != proposed.qr) rows.Add("QR edge   " + proposed.qr + " m");
                    if (current.tag != proposed.tag) rows.Add("AprilTag edge   " + proposed.tag + " m");
                    if (current.showGeometry != proposed.showGeometry) rows.Add(proposed.showGeometry ? "Show scan outlines" : "Hide scan outlines");
                }
                if (Stream)
                {
                    var stream = manager.GetComponent<G2RtspStream>();
                    if (!stream && proposed.rtsp) rows.Add("Add RTSP Stream to the manager");
                    if (current.rtsp != proposed.rtsp) rows.Add(proposed.rtsp ? "Enable RTSP" : "Disable RTSP");
                    if ((stream || proposed.rtsp) && (current.bind != proposed.bind || current.port != proposed.port ||
                        current.allowPortFallback != proposed.allowPortFallback || current.fps != proposed.fps ||
                        current.quality != proposed.quality || (!Panel && (current.source != proposed.source || current.automatic != proposed.automatic))))
                        rows.Add("Update RTSP   " + proposed.bind + " / " + proposed.port);
                }
                return rows;
            }
            internal bool Supports(int i)
            {
                if ((uint)i >= (uint)G2SdkInspector.Labels.Length) return false;
                if (!Panel || i < 2) return true;
                if (i >= (int)G2Feature.Calibration) return camera && space;
                if (i == (int)G2Feature.StaticGesture || i >= (int)G2Feature.QrCode) return space;
                return camera || (space && i == (int)G2Feature.Rgbd);
            }

            internal string Validate(G2Preferences p)
            {
                if ((p.mask & fixedOn) != fixedOn || (p.mask & fixedOff) != 0)
                    return "A scene object owns a conflicting feature. Select it to change the request.";
                if (!Panel)
                {
                    for (int i = 0; i < G2SdkInspector.Labels.Length; i++)
                        if (p.Has((G2Feature)i) && G2SdkManager.WithFeature(p.mask, (G2Feature)i, true) != p.mask)
                            return G2SdkInspector.SelectionNotice((G2Feature)i, p.mask, G2SdkManager.WithFeature(p.mask, (G2Feature)i, true))
                                ?? "Resolve conflicting startup features.";
                    if (p.rtsp && p.source != G2RtspSource.External && (p.Has(G2Feature.QrCode) || p.Has(G2Feature.AprilTag)))
                        return "Disable tag detection to stream the SDK camera.";
                }
                if (camera && space && (p.page < 0 || p.page >= Pages.Length)) return "Choose a valid start page.";
                if (camera && space && p.page == 4 && !HasDevice(p))
                    return "Enable Calibration or Device Diagnostics, or choose another start page.";
                if (camera && space && (p.mask & 3) == 0) return "Keep Key Input or Hand Tracking for navigation.";
                if (keysOnly && !p.Has(G2Feature.KeyInput)) return "Key Input is required in the Keys sample.";
                if (Stream && p.rtsp)
                {
                    if (camera && !p.Has(G2Feature.Rgb) && !p.Has(G2Feature.MrCapture))
                        return "Enable RGB or MR Capture for the RTSP button.";
                    if (!IPAddress.TryParse(p.bind, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
                        return "Enter a local IPv4 address or 0.0.0.0.";
                    if (p.port < 1 || p.port > 65535 || p.fps < 1 || p.fps > 15 || p.quality < 1 || p.quality > 99)
                        return "Check the RTSP port, frame rate and quality.";
                }
                return null;
            }
        }

        internal static Target Read(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene) ||
                PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Open a scene outside Prefab Mode.");
            var roots = scene.GetRootGameObjects();
            T[] All<T>() => roots.SelectMany(o => o.GetComponentsInChildren<T>(true)).ToArray();
            var managers = All<G2SdkManager>();
            if (managers.Length > 1 || (managers.Length == 1 && !managers[0].isActiveAndEnabled))
                throw new InvalidOperationException("Use one active G2 SDK Manager in this scene.");
            var t = new Target { scene = scene, manager = managers.FirstOrDefault() };
            var manager = t.manager;
            if (!manager) { t.current = G2Defaults.instance.Read(false); return t; }
            var listeners = All<SingrayKeyInput>();
            if (listeners.Length != 1 || listeners[0].gameObject != manager.gameObject)
                throw new InvalidOperationException("Check for duplicate key listeners in Project Setup.");
            foreach (var panel in All<IG2SensorPanel>())
            {
                if (panel.UsesSpatialTools) t.space = true;
                else t.camera = true;
            }
            t.keysOnly = !t.Panel && IsKeySample(roots);
            var settings = manager.GetComponent<G2SceneSettings>();
            var stream = manager.GetComponent<G2RtspStream>();
            var p = t.current = new G2Preferences
            {
                mask = 0, resolution = settings && t.Panel ? settings.rgbSize : manager.cameraOptions?.resolution ?? G2RgbSize.HD720,
                fisheye = manager.cameraOptions?.fisheyeIndex ?? 0, showGeometry = manager.showGeometry,
                qr = settings && t.Panel ? settings.qrWidthMeters : manager.qrWidthMeters,
                tag = settings && t.Panel ? settings.aprilTagWidthMeters : manager.aprilTagWidthMeters,
                page = settings ? settings.startPage : 0, imu = !settings || settings.imu,
                rtsp = t.camera ? (!settings || settings.rtsp) && (!stream || stream.enabled) : !t.Panel && stream && stream.enabled && (!settings || settings.rtsp)
            };
            if (stream)
            {
                p.bind = stream.bindAddress;
                p.source = stream.source;
                p.port = stream.port;
                p.allowPortFallback = stream.allowPortFallback;
                p.quality = stream.quality;
                p.fps = stream.frameRate;
                p.automatic = !t.Panel && stream.startOnEnable;
            }
            if (t.camera) p.source = G2RtspSource.External;
            if (!t.Panel && All<G2StandardScene>().Length > 0)
            {
                var state = t.standard = G2StandardSceneWindow.Inspect(scene);
                t.fixedOn = state.FixedOn;
                t.fixedOff = state.FixedOff;
                p.mask = state.Enabled;
                return t;
            }
            for (int i = 0; i < G2SdkInspector.Labels.Length; ++i)
            {
                var f = (G2Feature)i;
                if (i < 2 || !t.Panel ? manager.IsConfigured(f) : !settings || settings.Allows(f)) p.mask |= 1 << i;
            }
            if (t.Panel && !p.Has(G2Feature.HandTracking)) p.mask &= ~(1 << (int)G2Feature.StaticGesture);
            foreach (var module in All<G2FeatureModule>())
            {
                int index = (int)module.Feature;
                if ((uint)index >= (uint)t.modules.Length) throw new InvalidOperationException("Check the feature on " + module.name + ".");
                if (!t.modules[index] || module.isActiveAndEnabled) t.modules[index] = module;
                int bit = 1 << index;
                if (module.isActiveAndEnabled) t.fixedOn |= bit;
                else if (!t.Panel) t.fixedOff |= bit;
            }
            if ((t.fixedOn & 4) != 0) t.fixedOn |= 2;
            t.fixedOff &= ~t.fixedOn;
            p.mask |= t.fixedOn;
            return t;
        }

        static void Record(Component c)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            EditorUtility.SetDirty(c);
        }

        internal static void Apply(Scene scene, G2Preferences p)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene != SceneManager.GetActiveScene() ||
                EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
                throw new InvalidOperationException("Apply to the active scene in Edit Mode.");
            var t = Read(scene);
            if (!t.manager) throw new InvalidOperationException("Use Project Setup to connect this scene first.");
            string problem = t.Validate(p);
            if (problem != null) throw new InvalidOperationException(problem);

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                var manager = t.manager;
                Undo.RegisterCompleteObjectUndo(manager, Edit);
                if (t.Panel)
                {
                    var settings = manager.GetComponent<G2SceneSettings>() ?? Undo.AddComponent<G2SceneSettings>(manager.gameObject);
                    Undo.RecordObject(settings, Edit);
                    for (int i = 0; i < G2SdkInspector.Labels.Length; ++i)
                        if (t.Supports(i)) settings.SetAvailable((G2Feature)i, p.Has((G2Feature)i));
                    settings.imu = p.imu;
                    settings.rtsp = t.camera && p.rtsp;
                    settings.rgbSize = p.resolution;
                    settings.qrWidthMeters = p.qr;
                    settings.aprilTagWidthMeters = p.tag;
                    if (t.camera && t.space) settings.startPage = p.page;
                    Record(settings);
                }
                else
                {
                    if (t.standard == null)
                    {
                        // Convert startup requests to linked instances only on explicit Apply. Keep customer objects.
                        var root = new GameObject("G2 Features", typeof(G2StandardScene));
                        Undo.RegisterCreatedObjectUndo(root, Edit);
                        for (int i = 0; i < G2SdkInspector.Labels.Length; ++i)
                            manager.SetFeature((G2Feature)i, false);
                    }
                    G2StandardSceneWindow.Apply(scene, p.mask);
                }
                manager.cameraOptions ??= new G2CameraOptions();
                if (!t.Panel || t.camera) manager.cameraOptions.resolution = p.resolution;
                if (!t.Panel) manager.cameraOptions.fisheyeIndex = p.fisheye;
                if (!t.Panel || t.space)
                {
                    manager.qrWidthMeters = p.qr;
                    manager.aprilTagWidthMeters = p.tag;
                    manager.showGeometry = p.showGeometry;
                }
                Record(manager);
                if (!t.Panel && manager.TryGetComponent<G2SceneSettings>(out var previous))
                {
                    Undo.RecordObject(previous, Edit);
                    previous.rtsp = p.rtsp;
                    Record(previous);
                }
                var stream = manager.GetComponent<G2RtspStream>();
                if (t.Stream && (stream || p.rtsp))
                {
                    if (!stream) stream = Undo.AddComponent<G2RtspStream>(manager.gameObject);
                    Undo.RecordObject(stream, Edit);
                    stream.enabled = p.rtsp;
                    stream.startOnEnable = !t.Panel && p.rtsp && p.automatic;
                    stream.source = t.camera ? G2RtspSource.External : p.source;
                    stream.bindAddress = p.bind;
                    stream.port = p.port;
                    stream.allowPortFallback = p.allowPortFallback;
                    stream.frameRate = p.fps;
                    stream.quality = p.quality;
                    Record(stream);
                }
                Undo.SetCurrentGroupName(Edit);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }
        Target view;
        G2Preferences draft;
        string message, error, notice, exportPath;
        bool events, extra, showChanges, deviceDetails, pending, active;
        bool inputOpen = true, cameraOpen = true, spatialOpen = true, deviceOpen = true, streamOpen = true;
        int expanded = -1;
        G2Feature preview = G2Feature.Rgb;
        double repaintAt;
        Vector2 scroll, playScroll;

        public override void OnActivate(string searchContext, UnityEngine.UIElements.VisualElement rootElement)
        {
            active = true;
            Undo.undoRedoPerformed += OnUndo;
            EditorApplication.update += RefreshLive;
            EditorApplication.playModeStateChanged += OnPlay;
            EditorApplication.hierarchyChanged += OnHierarchy;
            Reload();
        }

        public override void OnDeactivate()
        {
            active = false;
            Undo.undoRedoPerformed -= OnUndo;
            EditorApplication.update -= RefreshLive;
            EditorApplication.playModeStateChanged -= OnPlay;
            EditorApplication.hierarchyChanged -= OnHierarchy;
        }

        void OnHierarchy()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && view != null && !view.manager) Reload();
        }

        void RefreshLive()
        {
            if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < repaintAt) return;
            repaintAt = EditorApplication.timeSinceStartup + .2;
            Repaint();
        }

        bool SameSettings(Target latest)
        {
            return view != null && view.scene == latest.scene && view.manager && view.manager == latest.manager &&
                view.camera == latest.camera && view.space == latest.space && view.keysOnly == latest.keysOnly &&
                view.fixedOn == latest.fixedOn && view.fixedOff == latest.fixedOff &&
                (view.standard == null) == (latest.standard == null) &&
                JsonUtility.ToJson(view.current) == JsonUtility.ToJson(latest.current);
        }

        void OnUndo()
        {
            // A binding edit or an unrelated scene edit must not discard pending checklist options.
            if (view != null && view.manager && draft != null && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                try
                {
                    var latest = Read(SceneManager.GetActiveScene());
                    if (SameSettings(latest))
                    {
                        view = latest;
                        Repaint();
                        return;
                    }
                }
                catch (InvalidOperationException) { /* Re-evaluate setup on the next draw. */ }
            }
            Reload();
        }

        void OnPlay(PlayModeStateChange state) => Reload();
        void Reload()
        {
            error = message = notice = exportPath = null;
            playScroll = Vector2.zero;
            view = null;
            draft = null;
            expanded = -1;
            Repaint();
        }

        static bool Ready()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget xr) || !xr)
                return false;
            var settings = xr.SettingsForBuildTarget(BuildTargetGroup.Android);
            var loader = settings ? settings.Manager : null;
            return loader && !settings.InitManagerOnStart && !loader.automaticLoading && !loader.automaticRunning &&
                loader.activeLoaders.Count == 1 && loader.activeLoaders[0] is G2NativeXRLoader;
        }

        static bool Heading(string text, ref bool open)
        {
            return open = EditorGUILayout.Foldout(open, text, true, EditorStyles.foldoutHeader);
        }

        // Scene changes and native dialogs can reset IMGUI's active layout groups.
        void AfterLayout(Scene original, Action action)
        {
            if (pending) return;
            pending = true;
            EditorApplication.delayCall += () =>
            {
                try
                {
                    if (!active || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                        BuildPipeline.isBuildingPlayer || original != SceneManager.GetActiveScene()) return;
                    action();
                }
                catch (ExitGUIException) { throw; }
                catch (Exception ex) { error = ex.Message; }
                finally
                {
                    pending = false;
                    if (active) Repaint();
                }
            };
        }

        public override void OnGUI(string searchContext)
        {
            try { Draw(); }
            catch (ExitGUIException) { throw; }
            catch (Exception ex) { error = ex.Message; EditorGUILayout.HelpBox(error, MessageType.Error); }

        }

        void Draw()
        {
            var scene = SceneManager.GetActiveScene();
            bool play = EditorApplication.isPlayingOrWillChangePlaymode;
            bool android = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
            bool urp = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField((android ? "Android" : "Select Android") +
                    (Ready() ? "    /    G2 Native XR" : "    /    Check provider") +
                    (urp ? "    /    URP" : "    /    Check URP"), EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(play))
                    if (GUILayout.Button("Project Setup", GUILayout.Width(105))) EditorApplication.ExecuteMenuItem("SiNGRAY/Project Setup");
            }
            using (new EditorGUI.DisabledScope(play || pending))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("New Standard Scene", "Create a scene with the official rig. Applies Android and MRTK settings.")))
                    AfterLayout(scene, () => ChangeScene(true));
                if (GUILayout.Button("Open Scene")) AfterLayout(scene, () => ChangeScene(false));
                if (GUILayout.Button(new GUIContent("Check setup", "Review the active scene, Android, MRTK and XR configuration before building.")))
                    EditorApplication.ExecuteMenuItem("SiNGRAY/Project Validation");
                if (GUILayout.Button("Refresh", GUILayout.Width(70))) Reload();
            }
            if (view == null || view.scene != scene || !view.scene.isLoaded || (!view.manager && view.manager is object))
            {
                view = Read(scene);
                draft = view.current.Copy();
                error = message = notice = exportPath = null;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                string name = string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name;
                EditorGUILayout.LabelField(name + (scene.isDirty ? " *" : "") + (view.Panel ? "   /   Available controls" : "   /   Startup features"), EditorStyles.boldLabel);
                if (view.manager && GUILayout.Button("Select Manager", EditorStyles.miniButton, GUILayout.Width(110)))
                    Selection.activeGameObject = view.manager.gameObject;
            }
            if (play)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(true))
                        GUILayout.Button("Apply to Scene", GUILayout.Width(138), GUILayout.Height(24));
                    EditorGUILayout.LabelField("Exit Play Mode to edit settings.", EditorStyles.wordWrappedMiniLabel);
                }
                Live();
                return;
            }
            if (!view.manager && G2ManagerSetup.DrawExistingInput(scene)) { Reload(); GUIUtility.ExitGUI(); }
            string problem = view.Validate(draft);
            using (new EditorGUI.DisabledScope(pending))
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!view.manager || problem != null))
                {
                    var tint = GUI.backgroundColor;
                    bool apply;
                    try
                    {
                        GUI.backgroundColor = EditorGUIUtility.isProSkin ? new Color(.35f, .84f, 1f) : new Color(.54f, .82f, 1f);
                        apply = GUILayout.Button(new GUIContent("Apply to Scene", "Apply pending options to the active scene. Save the scene to keep your changes."),
                            GUILayout.MinWidth(125), GUILayout.MaxWidth(200), GUILayout.Height(29));
                    }
                    finally { GUI.backgroundColor = tint; }
                    if (apply)
                    {
                        var selected = draft.Copy();
                        AfterLayout(scene, () =>
                        {
                            var latest = Read(scene);
                            if (!SameSettings(latest))
                                throw new InvalidOperationException("Scene settings changed. Refresh before applying.");
                            Apply(scene, selected);
                            view = Read(scene);
                            draft = view.current.Copy();
                            error = notice = null;
                            message = "Applied. Save the scene with Ctrl+S.";
                        });
                    }
                }
                if (GUILayout.Button("Use Defaults", GUILayout.MaxWidth(125), GUILayout.Height(29)))
                {
                    draft = G2Defaults.instance.Read(view.Panel);
                    draft.mask = (draft.mask | view.fixedOn) & ~view.fixedOff;
                    message = "Defaults loaded. Apply to update this scene.";
                    error = notice = null;
                }
                using (new EditorGUI.DisabledScope(problem != null))
                    if (GUILayout.Button("Save Defaults", GUILayout.MaxWidth(125), GUILayout.Height(29)))
                    {
                        G2Defaults.instance.Store(draft, view.Panel);
                        message = view.Panel ? "Sample defaults saved." : "Startup defaults saved.";
                        error = notice = null;
                    }
                GUILayout.FlexibleSpace();
            }
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
            else if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.Warning);
            else if (!string.IsNullOrEmpty(notice)) EditorGUILayout.HelpBox(notice, MessageType.Info);
            else if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            using (var area = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = area.scrollPosition;
                if (view.manager)
                {
                    var changes = view.Changes(draft);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        showChanges = EditorGUILayout.Foldout(showChanges, "Show changes (" + changes.Count + ")", true);
                        if (GUILayout.Button(new GUIContent("Revert", "Discard unapplied options. Direct scene bindings are preserved."),
                            EditorStyles.miniButton, GUILayout.Width(64)))
                        {
                            Reload();
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (showChanges)
                    {
                        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                        {
                            EditorGUILayout.LabelField(view.Panel ? "Sample controls are available on demand." :
                                "Startup prefabs request features when enabled. Disabling preserves bindings.", EditorStyles.wordWrappedLabel);
                            foreach (var item in changes) EditorGUILayout.LabelField(item, EditorStyles.wordWrappedLabel);
                            EditorGUILayout.LabelField("Bindings update immediately. Apply options and save before checking setup.", EditorStyles.wordWrappedMiniLabel);
                        }
                    }
                }
                using var edits = new EditorGUI.ChangeCheckScope();
                if (view.camera && view.space)
                    draft.page = EditorGUILayout.Popup("Start page", draft.page, HasDevice(draft) ? Pages : BasicPages);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                if (Heading("Input", ref inputOpen))
                {
                    Rows(0, 3);
                    if (view.manager && (events = EditorGUILayout.Foldout(events, "Key Bindings", true)))
                    {
                        EditorGUILayout.LabelField("Scene events update immediately.", EditorStyles.miniLabel);
                        using var keys = new SerializedObject(view.manager.GetComponent<SingrayKeyInput>());
                        EditorGUILayout.PropertyField(keys.FindProperty("mappingProfile"));
                        EditorGUILayout.LabelField("Default: Confirm, Back, volume and dial. Knob press and Adjust need a matching profile.",
                            EditorStyles.wordWrappedMiniLabel);
                        foreach (string name in Events)
                        {
                            var field = keys.FindProperty(name);
                            if (field != null) EditorGUILayout.PropertyField(field, true);
                        }
                        keys.ApplyModifiedProperties();
                    }
                }
                if (!view.keysOnly)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    if (Heading("Camera & sensors", ref cameraOpen))
                    {
                        Rows(3, 10);
                        if (view.camera) draft.imu = EditorGUILayout.ToggleLeft("IMU", draft.imu);
                        if (!view.Panel || view.camera)
                        {
                            draft.resolution = (G2RgbSize)EditorGUILayout.EnumPopup("RGB resolution", draft.resolution);
                            if (draft.resolution == G2RgbSize.UHD4K)
                                EditorGUILayout.HelpBox(G2SdkInspector.VideoOnly, MessageType.Info);
                        }
                        if (!view.Panel && draft.Has(G2Feature.Fisheye))
                            draft.fisheye = EditorGUILayout.IntSlider("Fisheye channel", draft.fisheye, 0, 3);
                        if (view.camera) EditorGUILayout.LabelField("IMU shows motion readings in Camera. Test on G2.", EditorStyles.wordWrappedMiniLabel);
                        if (view.Stream && GUILayout.Button("Open RGB Frame API", EditorStyles.miniButton, GUILayout.MaxWidth(180)))
                            EditorApplication.ExecuteMenuItem("SiNGRAY/Camera Data/Open RGB Frame API");
                    }
                    if (view.space || !view.Panel)
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    if (Heading("Spatial", ref spatialOpen))
                    {
                        Rows((int)G2Feature.QrCode, (int)G2Feature.Calibration);
                        if (draft.Has(G2Feature.QrCode)) draft.qr = Mathf.Max(.01f, EditorGUILayout.FloatField("QR edge (m)", draft.qr));
                        if (draft.Has(G2Feature.AprilTag)) draft.tag = Mathf.Max(.01f, EditorGUILayout.FloatField("AprilTag edge (m)", draft.tag));
                        if (draft.Has(G2Feature.MeshScan) || draft.Has(G2Feature.PlaneDetection))
                            draft.showGeometry = EditorGUILayout.ToggleLeft("Show scan outlines", draft.showGeometry);
                    }
                    if (view.Supports((int)G2Feature.Calibration))
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    if (Heading("Device", ref deviceOpen))
                    {
                        Rows((int)G2Feature.Calibration, G2SdkInspector.Labels.Length);
                        if (view.Panel && !HasDevice(draft))
                            EditorGUILayout.LabelField("Enable either control to show the Device page.", EditorStyles.wordWrappedMiniLabel);
                    }
                    if (view.Stream) Streaming();
                }
                if (edits.changed) error = message = null;
            }
        }

        void Rows(int first, int end)
        {
            for (int i = first; i < end; ++i)
            {
                if (!view.Supports(i)) continue;
                var f = (G2Feature)i;
                int bit = 1 << i;
                bool locked = ((view.fixedOn | view.fixedOff) & bit) != 0;
                bool was = draft.Has(f);
                var guide = G2SdkInspector.GetGuide(f);
                var module = view.Module(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool next;
                    string label = G2SdkInspector.Labels[i];
                    if (view.space && !view.camera && f == G2Feature.Rgbd) label += " (QR Auto)";
                    using (new EditorGUI.DisabledScope(locked))
                        next = EditorGUILayout.ToggleLeft(new GUIContent(label, view.Panel ? guide.Sample : guide.Setup), was,
                            GUILayout.MinWidth(132), GUILayout.MaxWidth(184));
                    if (was != next)
                    {
                        int mask = view.Panel && i > 2 ? (next ? draft.mask | bit : draft.mask & ~bit) :
                            G2SdkManager.WithFeature(draft.mask, f, next);
                        if ((mask & view.fixedOn) == view.fixedOn && (mask & view.fixedOff) == 0)
                        {
                            notice = G2SdkInspector.SelectionNotice(f, draft.mask, mask);
                            draft.mask = mask;
                            if (view.camera && view.space && draft.page == 4 && !HasDevice(draft))
                            {
                                draft.page = draft.Has(G2Feature.KeyInput) ? 0 : 1;
                                notice = "Device is hidden. The start page changed to " + Pages[draft.page] + ".";
                            }
                        }
                        else
                        {
                            int blocked = (mask & view.fixedOff) | (view.fixedOn & ~mask);
                            notice = label + " stayed unchanged. Select the scene object controlling " +
                                G2SdkInspector.Names(blocked) + " and update its request first.";
                        }
                    }
                    if (locked) GUILayout.Label("Scene", EditorStyles.miniLabel, GUILayout.Width(42));
                    if (GUILayout.Toggle(expanded == i, "Guide", EditorStyles.miniButton, GUILayout.Width(57)))
                        expanded = i;
                    else if (expanded == i) expanded = -1;
                    if (module && GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(60)))
                    {
                        Selection.activeGameObject = module.gameObject;
                        EditorGUIUtility.PingObject(module);
                    }
                    else if (!module && !view.Panel && GUILayout.Button("Prefab", EditorStyles.miniButton, GUILayout.Width(60)))
                        G2SdkInspector.SelectPrefab(f);
                    GUILayout.FlexibleSpace();
                }
                if (expanded != i) continue;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    string tip = view.Panel ? guide.Sample : guide.Setup;
                    if (f == G2Feature.Rgbd && view.space && !view.camera)
                        tip = "Enable QR Code and RGBD for QR Auto. Keep all four corners visible.";
                    if (f == G2Feature.Rgbd && view.camera && !view.space)
                        tip = "Open RGBD to pick a pixel with valid depth in Camera.";
                    if (f == G2Feature.HandTracking && view.keysOnly)
                        tip = "Use hand tracking to press the virtual controls on the Keys page.";
                    EditorGUILayout.LabelField(tip, EditorStyles.wordWrappedLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Open API", EditorStyles.miniButton, GUILayout.Width(95))) G2SdkInspector.OpenApi(f);
                        if (f == G2Feature.KeyInput && view.manager && GUILayout.Button("Key Bindings", EditorStyles.miniButton, GUILayout.Width(110))) events = true;
                    }
                    if (!view.Panel && module) DrawBindings(module);
                    else if (!view.Panel && !locked && view.manager)
                        EditorGUILayout.LabelField("Enable and apply to place a linked prefab.", EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        static void DrawBindings(G2FeatureModule module)
        {
            if (module.Feature == G2Feature.HandTracking) return;
            EditorGUILayout.LabelField("Scene bindings update immediately.", EditorStyles.miniLabel);
            using (var binding = new SerializedObject(module))
            {
                if (module.IsCamera)
                    EditorGUILayout.PropertyField(binding.FindProperty("preview"), new GUIContent("Preview (optional)"));
                else
                {
                    if (module.IsDetector)
                    {
                        EditorGUILayout.PropertyField(binding.FindProperty("trackingOrigin"));
                        EditorGUILayout.PropertyField(binding.FindProperty("marker"));
                    }
                    EditorGUILayout.PropertyField(binding.FindProperty("onValue"));
                }
                binding.ApplyModifiedProperties();
            }
        }

        void Streaming()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (!Heading("Streaming", ref streamOpen)) return;
                using (new EditorGUILayout.HorizontalScope())
                {
                    draft.rtsp = EditorGUILayout.ToggleLeft("RTSP video", draft.rtsp, GUILayout.MaxWidth(184));
                    if (GUILayout.Button("Open API", EditorStyles.miniButton, GUILayout.Width(78)))
                        G2SdkInspector.OpenSource("Assets/SiNGRAY/Features/G2RtspStream.cs", "public bool StartStreaming(");
                    GUILayout.FlexibleSpace();
                }
                if (!draft.rtsp) return;
                if (view.camera) EditorGUILayout.LabelField("Source", "Camera page   /   MR or RGB");
                else
                {
                    draft.source = (G2RtspSource)EditorGUILayout.EnumPopup("Source", draft.source);
                    draft.automatic = EditorGUILayout.ToggleLeft("Start on enable", draft.automatic);
                }
                draft.port = EditorGUILayout.IntField("Preferred TCP port", draft.port);
                draft.allowPortFallback = EditorGUILayout.ToggleLeft(
                    new GUIContent("Try next ports if busy", "Try up to nine higher ports. Use the URL shown after starting RTSP."),
                    draft.allowPortFallback);
                if (extra = EditorGUILayout.Foldout(extra, "Video & network", true))
                {
                    draft.fps = EditorGUILayout.IntSlider("Frame rate", draft.fps, 1, 15);
                    draft.quality = EditorGUILayout.IntSlider("JPEG quality", draft.quality, 1, 99);
                    draft.bind = EditorGUILayout.TextField("Bind IPv4", draft.bind);
                }
                EditorGUILayout.SelectableLabel("rtsp://" + (draft.bind == "0.0.0.0" ? "<device-ip>" : draft.bind) +
                    ":" + draft.port + "/stream/0", EditorStyles.textField, GUILayout.Height(19));
                EditorGUILayout.LabelField("No authentication. Use a trusted LAN and RTSP over TCP. Check the live URL after starting.",
                    EditorStyles.wordWrappedMiniLabel);
            }
        }

        void Live()
        {
            var manager = view.manager;
            if (!manager || manager != G2SdkManager.Active || manager.Cameras == null || manager.Geometry == null)
            {
                EditorGUILayout.HelpBox("Waiting for the active G2 SDK Manager.", MessageType.Info);
                return;
            }
            using (var area = new EditorGUILayout.ScrollViewScope(playScroll))
            using (new EditorGUILayout.VerticalScope(GUILayout.MaxWidth(590)))
            {
                playScroll = area.scrollPosition;
                EditorGUILayout.LabelField("Play Mode   /   Editor simulation", EditorStyles.boldLabel);
                if (view.Panel)
                    EditorGUILayout.LabelField("Use the sample in Game view to start sensors.", EditorStyles.wordWrappedLabel);
                if (manager.IsRequested(G2Feature.KeyInput))
                {
                    EditorGUILayout.LabelField("Last input", manager.LastInput);
                    if (manager.Keys && manager.Keys.IsListening && manager.Keys.IsSimulation)
                    {
                        int mapped = SimulationKeys(manager.Keys);
                        EditorGUILayout.LabelField("Key mapping", manager.Keys.ActiveMappingName);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            TestKey(manager.Keys, mapped, SingrayKeyCode.Confirm, "Confirm");
                            TestKey(manager.Keys, mapped, SingrayKeyCode.Back, "Back");
                            TestKey(manager.Keys, mapped, SingrayKeyCode.VolumeUp, "Vol +");
                            TestKey(manager.Keys, mapped, SingrayKeyCode.VolumeDown, "Vol -");
                        }
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            TestKey(manager.Keys, mapped, SingrayKeyCode.KnobButton, "Knob");
                            TestKey(manager.Keys, mapped, SingrayKeyCode.Adjustment, "Adjust");
                            if (GUILayout.Button("Dial -")) manager.Keys.SimulateKnob(-1);
                            if (GUILayout.Button("Dial +")) manager.Keys.SimulateKnob(1);
                        }
                        if (mapped != AllClickKeys)
                            EditorGUILayout.LabelField("Disabled keys have no active binding. Set Mapping Profile under Key Bindings before entering Play Mode.",
                                EditorStyles.wordWrappedMiniLabel);
                    }
                }
                bool any = false;
                for (int i = 0; i < G2SdkInspector.Labels.Length; i++)
                {
                    var feature = (G2Feature)i;
                    if (!view.Supports(i) || !manager.IsRequested(feature) || i >= (int)G2Feature.Calibration) continue;
                    any = true;
                    string status = manager.Status(feature);
                    if (feature == G2Feature.MeshScan) status += " / " + manager.Geometry.Meshes.Count + " blocks";
                    if (feature == G2Feature.PlaneDetection) status += " / " + manager.Geometry.Planes.Count + " planes";
                    if (feature == G2Feature.PointCloud) status += " / " + manager.Cameras.PointCount + " points";
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(G2SdkInspector.Labels[i], GUILayout.Width(118));
                        EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel, GUILayout.MaxWidth(204));
                        if (!view.Panel && i >= (int)G2Feature.Rgb && i <= (int)G2Feature.MrCapture &&
                            manager.Cameras.IsLive(feature))
                        {
                            if (!manager.Cameras.IsLive(preview)) preview = feature;
                            if (GUILayout.Toggle(preview == feature, "Preview", EditorStyles.miniButton, GUILayout.Width(66)))
                                preview = feature;
                        }
                        GUILayout.FlexibleSpace();
                    }
                }
                bool device = view.Supports((int)G2Feature.Calibration);
                bool calibration = device && (view.Panel ? view.current.Has(G2Feature.Calibration) : manager.IsRequested(G2Feature.Calibration));
                bool diagnostics = device && (view.Panel ? view.current.Has(G2Feature.DeviceDiagnostics) : manager.IsRequested(G2Feature.DeviceDiagnostics));
                if (calibration || diagnostics) any = true;
                if (!any && !view.Panel) EditorGUILayout.HelpBox("Exit Play Mode and apply a startup feature to test it here.", MessageType.Info);
                LiveStream();
                if (!view.Panel && manager.IsRequested(preview))
                {
                    var texture = manager.Cameras.GetTexture(preview);
                    if (texture)
                    {
                        EditorGUILayout.LabelField(G2SdkInspector.Labels[(int)preview] + "   /   " +
                            texture.width + " x " + texture.height, EditorStyles.miniBoldLabel);
                        G2SdkInspector.DrawTexture(texture, preview);
                    }
                }
                if (calibration)
                    EditorGUILayout.LabelField("Calibration", "G2 device required");
                if (diagnostics && manager.Diagnostics != null)
                {
                    var service = manager.Diagnostics;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        deviceDetails = EditorGUILayout.Foldout(deviceDetails, "Device Diagnostics", true);
                        if (GUILayout.Button("Export JSON", EditorStyles.miniButton, GUILayout.Width(102)))
                            exportPath = service.TryExport(out var path) ? path : null;
                    }
                    EditorGUILayout.LabelField(service.Status, EditorStyles.wordWrappedMiniLabel);
                    if (!string.IsNullOrEmpty(exportPath))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.SelectableLabel(exportPath, EditorStyles.textField, GUILayout.Height(19));
                            if (GUILayout.Button("Copy path", EditorStyles.miniButton, GUILayout.Width(80)))
                                EditorGUIUtility.systemCopyBuffer = exportPath;
                        }
                    }
                    if (deviceDetails)
                    {
                        var lines = service.Lines;
                        if (lines != null) EditorGUILayout.LabelField(string.Join("\n", lines), EditorStyles.wordWrappedLabel);
                    }
                }
            }
        }

        const int DefaultClickKeys = (1 << (int)SingrayKeyCode.Confirm) | (1 << (int)SingrayKeyCode.Back) |
            (1 << (int)SingrayKeyCode.VolumeUp) | (1 << (int)SingrayKeyCode.VolumeDown);
        const int AllClickKeys = DefaultClickKeys | (1 << (int)SingrayKeyCode.KnobButton) | (1 << (int)SingrayKeyCode.Adjustment);

        internal static int SimulationKeys(SingrayKeyInput keys)
        {
            if (!keys || !keys.IsListening || !keys.IsSimulation) return 0;
            // Automatic device-name profiles are resolved only on hardware.
            using var serialized = new SerializedObject(keys);
            var profile = serialized.FindProperty("mappingProfile").objectReferenceValue as SingrayKeyMappingProfile;
            if (!profile) return keys.ActiveMappingName == "NativeSDK Default" ? DefaultClickKeys : 0;
            if (keys.ActiveMappingName != profile.name || profile.bindings == null) return 0;
            int result = 0;
            foreach (var binding in profile.bindings) result |= 1 << (int)binding.key;
            return result & AllClickKeys;
        }

        static void TestKey(SingrayKeyInput keys, int mapped, SingrayKeyCode code, string caption)
        {
            using (new EditorGUI.DisabledScope((mapped & (1 << (int)code)) == 0))
                if (GUILayout.Button(caption)) keys.SimulateKeyClick(code);
        }

        void LiveStream()
        {
            var stream = view.manager.GetComponent<G2RtspStream>();
            if (view.camera && view.current.rtsp) EditorGUILayout.HelpBox("On the Camera page, enable RGB or MR and press Start RTSP.", MessageType.Info);
            if (stream && stream.isActiveAndEnabled)
            {
                EditorGUILayout.LabelField("RTSP", stream.Status);
                EditorGUILayout.LabelField("Receivers / frames", stream.ReceiverCount + " / " + stream.SentFrames);
                if (stream.IsRunning)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.SelectableLabel(stream.Url, EditorStyles.textField, GUILayout.Height(19));
                        if (GUILayout.Button("Copy URL", EditorStyles.miniButton, GUILayout.Width(78)))
                            EditorGUIUtility.systemCopyBuffer = stream.Url;
                    }
                }
                if (!view.Panel && GUILayout.Button(stream.IsRunning ? "Stop RTSP" : "Start RTSP"))
                {
                    if (stream.IsRunning) stream.StopStreaming();
                    else stream.StartStreaming();
                }
            }
        }

        void ChangeScene(bool create)
        {
            var path = create ? EditorUtility.SaveFilePanelInProject("Create G2 Standard Scene", "G2Standard", "unity", "Choose a new path.")
                : FileUtil.GetProjectRelativePath(EditorUtility.OpenFilePanel("Open Scene", Application.dataPath, "unity"));
            if (string.IsNullOrEmpty(path)) return;
            if (create)
            {
                if (!EditorUtility.DisplayDialog("Create G2 standard scene?",
                    "Create a separate scene with the MRTK XR Rig and apply G2 Android and MRTK settings. " +
                    "Assign the supplied URP asset if no pipeline is active. Keep the current build scene list.",
                    "Create and configure", "Cancel")) return;
                if (!G2StandardSceneSetup.Create(path).IsValid()) return;
            }
            else
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !AssetDatabase.LoadAssetAtPath<SceneAsset>(path))
                    throw new InvalidOperationException("Choose a project scene in Assets.");
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(path);
            }
            Reload();
        }
    }
}
