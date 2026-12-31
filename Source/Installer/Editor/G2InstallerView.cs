using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Package = UnityEditor.PackageManager.PackageInfo;
using Button = UnityEngine.UIElements.Button;

namespace Singray.Install
{
    public sealed partial class G2Installer
    {
        const string RestartKey = "SiNGRAY.G2.Restart";
        int track = 3;
        bool fresh, demo = true, failed;
        string message;
        [NonSerialized] bool maintenance, scheduled, lastIdle;
        [NonSerialized] BuildTarget lastTarget;
        [NonSerialized] VisualElement content, banner;
        [NonSerialized] Label notice;
        [NonSerialized] bool dark;
        static Color Ink(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        Color Surface => Ink(dark ? 0x292e37 : 0xffffff);
        Color Base => Ink(dark ? 0x1d222a : 0xf2f5f8);
        Color Line => Ink(dark ? 0x3d444f : 0xdae1e8);
        Color Title => Ink(dark ? 0xf0f4fa : 0x192637);
        Color Muted => Ink(dark ? 0xb0bccd : 0x526378);
        Color Accent => Ink(dark ? 0x5ae1ce : 0x006d63);
        Color Tint => Ink(dark ? 0x1a413f : 0xe2f6f1);
        Color Amber => Ink(dark ? 0xffca85 : 0x854100);

        [MenuItem("SiNGRAY/SDK Installer", false, 0)]
        public static void ShowInstaller()
        {
            bool existing = HasOpenInstances<G2Installer>();
            var window = GetWindow<G2Installer>("G2 SDK Installer");
            if (!existing && !window.docked)
            {
                var bounds = EditorGUIUtility.GetMainWindowPosition();
                var size = new Vector2(Mathf.Clamp(bounds.width - 48, 420, 500), Mathf.Clamp(bounds.height - 76, 340, 522));
                window.position = new Rect(bounds.center - size * 0.5f, size);
            }
            window.Show();
            window.Focus();
            G2Welcome.MarkOpened();
        }

        const string ChoiceFile = "Library/SiNGRAY.G2.Installer.choices.json";
        const string TrackKey = "SiNGRAY.G2.Track";
        const string SamplesKey = "SiNGRAY.G2.Samples";
        internal static bool WaitingForRestart => SessionState.GetInt(RestartKey, 0) != 0;

        // Keep UI choices in this project's Library, never in the SDK removal receipt.
        static JObject Choices()
        {
            try
            {
                Safe(ChoiceFile);
                if (File.Exists(ChoiceFile)) return JObject.Parse(File.ReadAllText(ChoiceFile));
            }
            catch (Exception e) { Debug.LogWarning("[G2-INSTALL] Cannot read installer choices. " + e.Message); }
            return new JObject();
        }

        internal static void RememberChoices(int version, bool samples, bool restart)
        {
            SessionState.SetInt(TrackKey, version);
            SessionState.SetBool(SamplesKey, samples);
            if (restart) SessionState.SetInt(RestartKey, version);
            try
            {
                Swap(ChoiceFile, new JObject { ["track"] = version, ["samples"] = samples,
                    ["resume"] = WaitingForRestart }.ToString());
            }
            catch (Exception e) { Debug.LogWarning("[G2-INSTALL] Check your choices after restarting. " + e.Message); }
        }

        internal static bool ResumePending
        {
            get
            {
                if (WaitingForRestart) return false;
                var resume = Choices()["resume"];
                return resume?.Type == JTokenType.Boolean && (bool)resume;
            }
        }

        internal static void ResumeShown()
        {
            if (!ResumePending) return;
            var saved = Choices();
            saved["resume"] = false;
            try { Swap(ChoiceFile, saved.ToString()); }
            catch (Exception e) { Debug.LogWarning("[G2-INSTALL] Cannot clear restart reminder. " + e.Message); }
        }

        // Check the selected payload and script hashes without reading large native archives on window focus.
        internal static bool CheckInstalled(int version, bool samples, out string next)
        {
            next = "Select Import SDK files to continue.";
            if (!File.Exists(Receipt)) return false;
            var record = ReadRecord();
            if ((int)record["track"] != version)
            {
                next = "Use MRTK " + record["track"] + " in this project.";
                return false;
            }

            var owned = (JObject)record["files"];
            var catalog = JObject.Parse(File.ReadAllText(FileFor("catalog.json")));
            string changed = null;
            var groups = version == 3 ? new[] { "MRTK3", "Core", "Hand3" } : new[] { "MRTK2", "Core" };
            foreach (var group in groups)
            foreach (var item in ((JObject)catalog[group]).Properties())
            {
                string path = item.Name;
                if (path.EndsWith(".meta", StringComparison.Ordinal)) continue;
                string prior = (string)owned[path];
                if (group == "Hand3" && !samples && prior == null) continue;
                Require(path.StartsWith("Assets/", StringComparison.Ordinal) && !path.Contains("..") &&
                    !path.Contains(":") && !path.Contains("\\"), "Unexpected SDK path.");
                if (!File.Exists(path))
                {
                    if (group == "Hand3" && samples) next = "Select Import SDK files to add samples.";
                    if (prior != null) next = Path.GetFileName(path) + " is missing. Review before importing.";
                    return false;
                }
                string expected = (string)item.Value;
                if (prior != null && prior != expected)
                {
                    next = "Update available. Select Import SDK files.";
                    return false;
                }
                if (path.EndsWith(".cs", StringComparison.Ordinal) && Digest(path) != expected)
                    changed = changed ?? Path.GetFileName(path);
            }
            next = changed == null ? null : changed + " differs locally. Review before importing.";
            return true;
        }

        void OnEnable()
        {
            minSize = new Vector2(420, 340);
            var choices = Choices();
            var current = Current();
            var files = new JObject();
            int installed = 0;
            try
            {
                if (File.Exists(Receipt))
                {
                    var record = ReadRecord();
                    installed = (int)record["track"];
                    files = (JObject)record["files"];
                }
            }
            catch (Exception e) { failed = true; message = e.Message; }
            if (installed != 0) track = installed;
            else if (File.Exists("Assets/SiNGRAY/Editor/G2LegacyDemo.cs") ||
                current.ContainsKey("com.microsoft.mixedreality.toolkit.foundation")) track = 2;
            else if (current.ContainsKey("org.mixedrealitytoolkit.core")) track = 3;
            else track = SessionState.GetInt(TrackKey, choices["track"]?.ToString() == "2" ? 2 : 3);

            bool importedCore = files["Assets/SiNGRAY/NativeXR/Editor/G2ProjectSetup.cs"] != null;
            bool withSamples = !importedCore || files["Assets/Scenes/G2AllInOne.unity"] != null;
            if (choices["samples"]?.Type == JTokenType.Boolean) withSamples = (bool)choices["samples"];
            demo = SessionState.GetBool(SamplesKey, withSamples);
            fresh = false;
            EditorApplication.projectChanged += RequestRefresh;
            EditorApplication.playModeStateChanged += PlayChanged;
        }
        void OnDisable()
        {
            EditorApplication.projectChanged -= RequestRefresh;
            EditorApplication.playModeStateChanged -= PlayChanged;
            EditorApplication.delayCall -= RefreshView;
            scheduled = false;
        }
        void PlayChanged(PlayModeStateChange state) => RequestRefresh();
        static bool CanEdit => !EditorApplication.isCompiling && !EditorApplication.isPlayingOrWillChangePlaymode &&
            !EditorApplication.isUpdating && !BuildPipeline.isBuildingPlayer;
        void OnInspectorUpdate()
        {
            if (CanEdit != lastIdle || EditorUserBuildSettings.activeBuildTarget != lastTarget) RequestRefresh();
        }
        void OnFocus() => RequestRefresh();
        void RequestRefresh()
        {
            if (scheduled || content == null) return;
            scheduled = true;
            EditorApplication.delayCall += RefreshView;
        }
        void RefreshView()
        {
            scheduled = false;
            if (this && content != null) BuildPage();
        }

        static void Space(VisualElement view, float x, float y)
        {
            view.style.paddingLeft = view.style.paddingRight = x;
            view.style.paddingTop = view.style.paddingBottom = y;
        }
        static void Edge(VisualElement view, float radius, Color line, int width = 0)
        {
            var s = view.style;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomRightRadius = s.borderBottomLeftRadius = radius;
            s.borderTopWidth = s.borderRightWidth = s.borderBottomWidth = s.borderLeftWidth = width;
            s.borderTopColor = s.borderRightColor = s.borderBottomColor = s.borderLeftColor = line;
        }
        static T Add<T>(VisualElement parent, T view) where T : VisualElement
        {
            parent.Add(view);
            var s = view.style;
            s.marginLeft = s.marginTop = s.marginRight = s.marginBottom = 0;
            s.flexShrink = 0;
            Space(view, 0, 0);
            return view;
        }
        static VisualElement Row(VisualElement parent)
        {
            var v = Add(parent, new VisualElement());
            v.style.flexDirection = FlexDirection.Row;
            v.style.alignItems = Align.Center;
            return v;
        }
        static VisualElement Fill(VisualElement parent)
        {
            var v = Add(parent, new VisualElement());
            v.style.flexGrow = v.style.flexShrink = 1;
            v.style.minWidth = 0;
            return v;
        }
        static Label Text(VisualElement parent, string value, int size, Color color, bool bold = false)
        {
            var label = Add(parent, new Label(value));
            label.style.fontSize = size;
            label.style.color = color;
            label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.pickingMode = PickingMode.Ignore;
            return label;
        }
        Button Control(VisualElement parent, string title, Action click, Color bg, Color fg, Color hover, int height = 32)
        {
            var b = Add(parent, new Button(click) { text = title });
            b.style.backgroundImage = StyleKeyword.None;
            b.style.backgroundColor = bg;
            b.style.color = fg;
            b.style.fontSize = 14;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.style.height = height;
            Edge(b, 6, Color.clear);
            Space(b, 9, 0);
            b.RegisterCallback<MouseEnterEvent>(_ => { if (b.enabledInHierarchy) b.style.backgroundColor = hover; });
            b.RegisterCallback<MouseLeaveEvent>(_ => b.style.backgroundColor = bg);
            b.RegisterCallback<FocusInEvent>(_ => Edge(b, 6, Ink(0x4299e1), 2));
            b.RegisterCallback<FocusOutEvent>(_ => Edge(b, 6, Color.clear));
            return b;
        }
        Button Command(VisualElement parent, string id, string title, Action click, bool primary, bool enabled)
        {
            var button = primary
                ? Control(parent, title, click, Ink(0x18c9ac), Ink(0x062e2e), Ink(0x43debf), 37)
                : Control(parent, title, click, Base, enabled ? Title : Muted, Line, 37);
            button.name = id;
            button.style.flexGrow = 1;
            button.SetEnabled(enabled);
            return button;
        }

        public void CreateGUI()
        {
            dark = EditorGUIUtility.isProSkin;
            var root = rootVisualElement;
            root.Clear();
            root.style.backgroundColor = Base;
            var header = Row(root);
            header.style.backgroundColor = Surface;
            Space(header, 18, 10);
            Text(header, "G2 SDK Installer", 21, Title, true);
            header.tooltip = Package.FindForAssembly(typeof(G2Installer).Assembly)?.version;
            Fill(header);
            var guide = Control(header, "Quick start", OpenGuide, Base, Muted, Line, 30);
            guide.name = "quick-start";
            guide.tooltip = "Open the local installation guide.";
            content = Fill(root);
            content.style.minHeight = 0;
            BuildPage();
        }

        void SwitchPage(bool tools)
        {
            if (maintenance == tools) return;
            maintenance = tools;
            preview = null;
            rollbackPackages = false;
            message = null;
            RequestRefresh();
        }
        void Tab(VisualElement row, string title, bool tools)
        {
            bool active = maintenance == tools;
            var slot = Fill(row);
            slot.style.flexBasis = 0;
            var button = Control(slot, title, () => SwitchPage(tools), Surface, active ? Accent : Muted, Base, 38);
            button.name = tools ? "maintenance" : "installation";
            var bar = Add(slot, new VisualElement());
            bar.style.height = 3;
            bar.style.backgroundColor = active ? Accent : Surface;
        }
        VisualElement Card(VisualElement parent)
        {
            var card = Add(parent, new VisualElement());
            card.style.backgroundColor = Surface;
            card.style.marginTop = 12;
            Edge(card, 9, Line, 1);
            return card;
        }
        void BuildPage()
        {
            var container = content;
            container.Clear();
            var nav = Row(container);
            nav.style.backgroundColor = Surface;
            Space(nav, 10, 0);
            Tab(nav, "Installation", false);
            Tab(nav, "Maintenance", true);
            var body = Add(container, new ScrollView(ScrollViewMode.Vertical));
            body.name = "body";
            body.style.flexShrink = body.style.flexGrow = 1;
            body.style.minHeight = 0;
            body.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            var page = Add(body, new VisualElement());
            Space(page, 16, 3);
            page.style.paddingBottom = 14;
            lastTarget = EditorUserBuildSettings.activeBuildTarget;
            bool android = lastTarget == BuildTarget.Android;
            bool idle = lastIdle = CanEdit;
            bool restart = WaitingForRestart;
            bool deps = false;
            string reason = "";
            try { CheckDeps(track); deps = true; }
            catch (Exception e) { reason = e.GetBaseException().Message; }
            bool sdk = false;
            string next = null;
            if (!maintenance && deps && idle && android && !restart)
            {
                try { sdk = CheckInstalled(track, demo, out next); }
                catch (Exception e) { next = e.GetBaseException().Message; }
            }
            if (!idle) Hint(page, "Wait for Edit Mode and compilation.");
            else if (!android) Hint(page, "Select Android in File > Build Settings.");
            else if (restart) Hint(page, "Restart Unity after package installation.");
            if (maintenance) Maintenance(page, idle, android);
            else
            {
                if (next != null) Hint(page, next);
                else if (sdk)
                {
                    var done = Text(page, track == 3 ? "SDK imported. Configure your scene in G2 Settings." :
                        "SDK imported. Review the MRTK 2 profile.", 14, Accent, true);
                    done.name = "sdk-imported";
                    done.style.marginTop = 10;
                }
                Installation(page, idle && android && !restart, deps, sdk, reason);
            }

            banner = Add(container, new VisualElement());
            Space(banner, 20, 9);
            notice = Text(banner, "", 14, Title);
            UpdateNotice();
        }
        void Hint(VisualElement parent, string text)
        {
            var box = Text(parent, text, 14, Amber);
            box.style.marginTop = 12;
            box.style.backgroundColor = Ink(dark ? 0x423829 : 0xfff0d6);
            Edge(box, 6, Color.clear);
            Space(box, 12, 9);
        }
        void UpdateNotice()
        {
            if (notice == null) return;
            banner.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
            banner.style.backgroundColor = failed ? Ink(dark ? 0x4c282f : 0xffe9e8) : Tint;
            notice.style.color = failed ? Ink(dark ? 0xffbfbc : 0x99282b) : Accent;
            notice.text = message ?? "";
        }
        void OpenGuide()
        {
            var path = Path.GetFullPath(Path.Combine(Payload, "..", "README.md"));
            if (File.Exists(path)) EditorUtility.OpenWithDefaultApp(path);
            else { failed = true; message = "The installation guide is missing. Check the installer package."; UpdateNotice(); }
        }

        void Choice(VisualElement row, int v, string label)
        {
            bool selected = v == track;
            var b = Control(row, label, () =>
            {
                if (track == v) return;
                track = v;
                message = null;
                fresh = false;
                RememberChoices(track, demo, false);
                RequestRefresh();
            }, selected ? Tint : Base, selected ? Accent : Muted, selected ? Tint : Line, 34);
            b.name = "mrtk-" + v;
            b.style.flexGrow = 1;
            b.style.flexBasis = 0;
            if (v == 2) b.style.marginLeft = 8;
            if (selected) Edge(b, 6, Accent, 1);
        }
        Toggle Option(VisualElement parent, string id, string title, bool value, Action<bool> change)
        {
            var t = Add(parent, new Toggle { name = id, value = value });
            t.style.flexDirection = FlexDirection.Row;
            t.style.alignItems = Align.Center;
            t.style.flexGrow = 1;
            t.style.flexBasis = 0;
            t.style.minWidth = 0;
            var input = t.Q(className: Toggle.inputUssClassName);
            if (input != null) input.style.display = DisplayStyle.None;
            var rail = Add(t, new VisualElement());
            rail.style.width = 29;
            rail.style.height = 16;
            rail.style.marginRight = 9;
            rail.pickingMode = PickingMode.Ignore;
            Edge(rail, 9, Color.clear);
            var knob = Add(rail, new VisualElement());
            knob.style.width = knob.style.height = 12;
            knob.style.marginTop = 2;
            knob.style.backgroundColor = Color.white;
            knob.pickingMode = PickingMode.Ignore;
            Edge(knob, 6, Color.clear);
            void Paint(bool on)
            {
                rail.style.backgroundColor = on ? Ink(0x069880) : Ink(dark ? 0x616b7b : 0x94a1b0);
                knob.style.marginLeft = on ? 15 : 2;
            }
            Paint(value);
            var text = Text(t, title, 14, Title);
            text.style.flexShrink = 1;
            t.RegisterValueChangedCallback(e => { Paint(e.newValue); change(e.newValue); });
            return t;
        }
        VisualElement Step(VisualElement parent, int n, bool current)
        {
            var row = Row(parent);
            if (n > 1) row.style.marginTop = 10;
            var number = Text(row, n.ToString(), 14, current ? Accent : Muted, true);
            number.style.width = number.style.height = 28;
            number.style.marginRight = 10;
            number.style.unityTextAlign = TextAnchor.MiddleCenter;
            number.style.backgroundColor = current ? Tint : Base;
            Edge(number, 14, Color.clear);
            return row;
        }

        void Installation(VisualElement page, bool available, bool deps, bool sdk, string reason)
        {
            var options = Card(page);
            Space(options, 12, 12);
            var versions = Row(options);
            Choice(versions, 3, "MRTK 3.0.0");
            Choice(versions, 2, "MRTK 2.8.3");
            bool canChoose = !WaitingForRestart && !File.Exists(Receipt);
            if (!canChoose) fresh = false;
            versions.SetEnabled(canChoose);
            var switches = Row(options);
            switches.style.marginTop = 14;
            var preset = Option(switches, "new-project", "New project preset", fresh, value =>
            {
                fresh = value;
            });
            preset.SetEnabled(canChoose);
            preset.tooltip = "For an empty project. Sets Android API, ARM64, IL2CPP, GLES3, input, color space and orientation.";
            var samples = Option(switches, "samples", "Include samples", demo, value =>
            {
                demo = value;
                RememberChoices(track, demo, false);
                RequestRefresh();
            });
            samples.style.marginLeft = 8;
            samples.tooltip = track == 3 ? "Import five G2 sample scenes and their build tool." : "Import the Hand demo.";

            var flow = Card(page);
            Space(flow, 12, 12);
            var one = Step(flow, 1, !deps && available);
            var install = Command(one, "deps", "Install dependencies", () => RunAction(
                () =>
                {
                    if (fresh && !EditorUtility.DisplayDialog("Apply new project preset?",
                        "This changes Android, input, color space and orientation settings. Use only in an empty project.",
                        "Apply preset", "Cancel")) return;
                    InstallDeps(track, fresh);
                    fresh = false;
                    RememberChoices(track, demo, true);
                },
                null), !deps && available, available);
            install.tooltip = deps ? "Packages detected. Run again to check dependencies." :
                track == 3 ? "New installs use the Unity registry for XR Hands 1.4.0. Restart Unity after installation." :
                "Restart Unity after package installation.";
            var two = Step(flow, 2, deps && !sdk);
            var import = Command(two, "import", "Import SDK files", () => RunAction(
                () =>
                {
                    RememberChoices(track, demo, false);
                    Import(track, demo);
                    fresh = false;
                }, null), deps && !sdk, available && deps);
            two.tooltip = deps ? "Adds Android files and Gradle templates. Conflicting files stop the import." : reason;
            bool ready = available && deps && sdk;
            var actions = Step(flow, 3, ready);
            if (track == 3)
            {
                const string settingsFile = "Assets/SiNGRAY/Features/Editor/G2SettingsProvider.cs";
                var window = Type.GetType("Singray.NativeXR.Editor.G2StandardSceneWindow, Assembly-CSharp-Editor");
                var open = window?.GetMethod("ShowWindow", System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
                bool imported = File.Exists(settingsFile) && open != null;
                var settings = Command(actions, "g2-settings", "G2 Settings", () => open.Invoke(null, null),
                    ready && imported, ready && imported);
                settings.tooltip = "Open the SiNGRAY G2 page in Project Settings.";
                if (ready && !imported) Hint(flow, "Click Import SDK files to add G2 Settings.");
                actions = Row(flow);
                actions.style.marginTop = 8;
                actions.style.marginLeft = 38;
            }
            if (!demo)
            {
                if (track == 3)
                    Command(actions, "setup", "Project Setup", () => EditorApplication.ExecuteMenuItem("SiNGRAY/Project Setup"), false, ready);
                else
                    Text(actions, "Use the MRTK 2 profile and native prefabs.", 14, Muted).style.flexShrink = 1;
                return;
            }
            if (track == 3)
            {
                var tools = Type.GetType("Singray.Installed.G2SampleBuild, Assembly-CSharp-Editor");
                const System.Reflection.BindingFlags entry = System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Static;
                var openHub = tools?.GetMethod("OpenAll", entry, null, Type.EmptyTypes, null);
                var showBuild = tools?.GetMethod("ShowWindow", entry, null, Type.EmptyTypes, null);
                bool hubReady = ready && openHub != null && File.Exists("Assets/Scenes/G2AllInOne.unity");
                Command(actions, "all-in-one", "All-in-One", () => openHub.Invoke(null, null), false, hubReady);
                var build = Command(actions, "build-samples", "Build Samples", () => showBuild.Invoke(null, null),
                    false, ready && showBuild != null);
                build.style.marginLeft = 8;
                if (ready && (!hubReady || showBuild == null)) Hint(flow, "Click Import SDK files to add the samples.");
                actions = Row(flow);
                actions.style.marginTop = 8;
                actions.style.marginLeft = 38;
            }
            actions.tooltip = track == 3 ? "Open one sample. Setup configures G2 and fills missing URP and Editor hand settings." :
                "Open the MRTK 2 Hand demo.";
            var hand = Command(actions, "hand", "Hand demo", () => RunAction(() => OpenDemo(track), null), track == 2 && ready, ready &&
                (track == 2 || File.Exists("Assets/Scenes/G2HandInteractionExamples.unity")));
            hand.tooltip = "In Play Mode, focus Game. Hold Space for the right hand and click to pinch.";
            if (track == 3)
            {
                var camera = Command(actions, "camera", "Camera Viewer", () => RunAction(OpenViewer, null),
                    false, ready && File.Exists("Assets/Scenes/G2CameraViewer.unity"));
                var space = Command(actions, "space", "Space", () => RunAction(OpenSpace, null),
                    false, ready && File.Exists("Assets/Scenes/G2Space.unity"));
                camera.style.marginLeft = space.style.marginLeft = 8;
            }
        }

        void Maintenance(VisualElement page, bool idle, bool android)
        {
            if (track == 3)
            {
                var support = Card(page);
                Space(support, 12, 12);
                var repair = Command(support, "repair", "Repair Editor hand simulation", () => RunAction(RepairEditor,
                    "See Console for the profile check."), true, idle && android);
                repair.tooltip = "Fill a missing Editor profile. Existing profiles and Android settings are preserved.";
            }
            var removal = Card(page);
            Space(removal, 12, 12);
            var section = Add(removal, new IMGUIContainer(() =>
            {
                var old = message;
                using (new EditorGUI.DisabledScope(!idle || EditorApplication.isPlayingOrWillChangePlaymode ||
                    EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)) DrawUninstall();
                if (old != message) UpdateNotice();
            }));
            section.name = "removal";
        }

        void RunAction(Action action, string note)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                action();
                failed = false;
                message = note;
            }
            catch (Exception ex)
            {
                failed = true;
                message = ex.GetBaseException().Message;
                Debug.LogError("[G2-INSTALL] " + message);
            }
            RequestRefresh();
        }
    }
}

