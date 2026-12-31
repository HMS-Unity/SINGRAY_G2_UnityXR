using System;
using System.Collections.Generic;
using System.IO;
using MixedReality.Toolkit.UX.Experimental;
using Singray.Foundation;
using Singray.G2;
using Singray.InputSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace Singray.Samples
{
    [DisallowMultipleComponent]
    public sealed class G2TestHub : MonoBehaviour
    {
        public G2KeyPanel keyPanel;
        public GameObject[] handObjects, cameraObjects, spaceObjects;
        public G2CameraViewer viewer;
        public G2SpaceSample space;

        enum Page { Keys, Hand, Camera, Space, Device }
        static readonly string[] Titles = { "Keys", "Hand", "Camera", "Space", "Device" };
        readonly Button[] tabs = new Button[Titles.Length];
        readonly List<XRBaseInteractable> handControls = new List<XRBaseInteractable>();
        TMP_Text pageHint;
        GameObject navigation;
        G2DevicePanel device;
        readonly HashSet<Button> traced = new HashSet<Button>();
        readonly HashSet<SingrayG2SensorStream> reported = new HashSet<SingrayG2SensorStream>();
        Page current, requested;
        bool switching, paused;
        float reuseAt, nextStatus, lastClick = -1;
        int meshCount, planeCount;
        SingrayG2Manager sdk;
        G2SdkManager manager;
        G2SceneSettings settings;
        StreamWriter log;

        void OnEnable()
        {
            if (navigation) navigation.SetActive(true);
            Application.logMessageReceived += CaptureLog;
            if (keyPanel && keyPanel.keys && !keyPanel.standalone)
            {
                keyPanel.keys.KeyClick += NavigateWithKey;
                keyPanel.keys.KnobRotated += TurnDial;
            }
            Debug.Log("[G2-Test] Open " + gameObject.scene.name + " " + Application.version);
        }

        void Start()
        {
            manager = keyPanel.keys.GetComponent<G2SdkManager>();
            settings = manager.GetComponent<G2SceneSettings>();
            bool keysAvailable = Available(Page.Keys);
            keyPanel.SetVisible(keysAvailable);
            MakeNavigation();
            if (keyPanel.standalone) return;
            if (viewer) viewer.InHub = true;
            foreach (var root in handObjects)
                if (root) handControls.AddRange(root.GetComponentsInChildren<XRBaseInteractable>(true));
            var initial = settings ? (Page)Mathf.Clamp(settings.startPage, 0, tabs.Length - 1) : Page.Keys;
            if (!Available(initial))
                for (int i = 0; i < tabs.Length; i++)
                    if (Available((Page)i)) { initial = (Page)i; break; }
            if (Available(initial) && initial != Page.Keys)
            {
                requested = initial;
                switching = true;
                ChangePage();
            }
            RefreshTabs();
        }

        bool Available(Page page)
        {
            if (!settings) return true;
            switch (page)
            {
                case Page.Keys: return settings.Allows(G2Feature.KeyInput);
                case Page.Hand: return settings.Allows(G2Feature.HandTracking);
                case Page.Device: return settings.Allows(G2Feature.DeviceDiagnostics) || settings.Allows(G2Feature.Calibration);
                case Page.Camera:
                    if (settings.imu) return true;
                    for (int i = (int)G2Feature.Rgb; i <= (int)G2Feature.MrCapture; ++i)
                        if (settings.Allows((G2Feature)i)) return true;
                    return false;
                default:
                    for (int i = (int)G2Feature.QrCode; i <= (int)G2Feature.PlaneDetection; ++i)
                        if (settings.Allows((G2Feature)i)) return true;
                    return settings.Allows(G2Feature.HandTracking) && settings.Allows(G2Feature.StaticGesture);
            }
        }

        void TurnDial(SingrayKnobEvent dial)
        {
            if (!paused && !switching && current == Page.Device && Available(Page.Keys)) device?.Step(dial.Steps);
        }

        void NavigateWithKey(SingrayKeyEvent key)
        {
            if (paused || switching || !navigation || keyPanel.standalone || !Available(Page.Keys)) return;
            if (current == Page.Device && device != null)
            {
                if (key.Key == SingrayKeyCode.Confirm) device.Activate();
                else if (key.Key == SingrayKeyCode.VolumeUp) device.Step(1);
                else if (key.Key == SingrayKeyCode.VolumeDown) device.Step(-1);
            }
            // Keep short Back clicks on the existing hand-enabled pages available for input tests.
            if (key.Key != SingrayKeyCode.Back ||
                (current != Page.Device && Available(Page.Hand) && key.HeldSeconds < .6f)) return;
            for (int offset = 1; offset < tabs.Length; ++offset)
            {
                var next = (Page)(((int)requested + offset) % tabs.Length);
                if (Available(next)) { Select(next); return; }
            }
        }

        void MakeNavigation()
        {
            var root = navigation = new GameObject("G2 Test Navigation", typeof(RectTransform), typeof(Canvas));
            root.layer = 5;
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = keyPanel.eye;
            canvas.sortingOrder = 20;
            var rect = (RectTransform)root.transform;
            rect.SetParent(keyPanel.eye.transform, false);
            rect.localPosition = new Vector3(0, .25f, 1.45f);
            rect.localScale = Vector3.one * .00075f;
            rect.sizeDelta = new Vector2(1000, 64);
            var hint = new GameObject("Navigation hint", typeof(RectTransform), typeof(TextMeshProUGUI));
            hint.layer = 5;
            pageHint = hint.GetComponent<TextMeshProUGUI>();
            pageHint.rectTransform.SetParent(rect, false);
            pageHint.rectTransform.anchoredPosition = keyPanel.standalone ? Vector2.zero : new Vector2(0, 58);
            pageHint.rectTransform.sizeDelta = new Vector2(1000, 48);
            pageHint.fontSize = 25;
            pageHint.alignment = TextAlignmentOptions.Center;
            pageHint.enableWordWrapping = false;
            pageHint.overflowMode = TextOverflowModes.Ellipsis;
            pageHint.raycastTarget = false;
            UpdateHint();
            if (keyPanel.standalone) return;
            root.AddComponent<TrackedDeviceGraphicRaycaster>();
            root.AddComponent<GraphicRaycaster>();
            float tabWidth = rect.sizeDelta.x / (Available(Page.Device) ? tabs.Length : tabs.Length - 1);
            for (int i = 0; i < tabs.Length; i++)
            {
                var item = new GameObject("Open " + Titles[i], typeof(RectTransform), typeof(Image), typeof(Button));
                item.layer = 5;
                var area = (RectTransform)item.transform;
                area.SetParent(rect, false);
                area.sizeDelta = new Vector2(tabWidth - 10, 64);
                area.anchoredPosition = new Vector2((i + .5f) * tabWidth - rect.sizeDelta.x / 2, 0);
                if (i == (int)Page.Device && !Available(Page.Device)) item.SetActive(false);
                var button = tabs[i] = item.GetComponent<Button>();
                button.targetGraphic = item.GetComponent<Image>();
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                var page = (Page)i;
                button.onClick.AddListener(() => Select(page));
                var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                label.layer = 5;
                var text = label.GetComponent<TextMeshProUGUI>();
                text.rectTransform.SetParent(area, false);
                text.rectTransform.sizeDelta = area.sizeDelta;
                text.font = space.summary.font;
                text.fontSize = 30;
                text.fontStyle = FontStyles.Bold;
                text.alignment = TextAlignmentOptions.Center;
                text.raycastTarget = false;
                text.text = Titles[i];
            }
        }

        string PageTip()
        {
            bool hands = Available(Page.Hand), keys = Available(Page.Keys);
            if (current == Page.Keys && keys)
            {
                bool received = keyPanel.EventCount > 0;
                if (!hands && !keyPanel.standalone && (Available(Page.Camera) || Available(Page.Space) || Available(Page.Device)))
                    return received ? "Turn the dial. Press Back to change pages." : "Press a key. Use Back to change pages.";
                if (hands && !keyPanel.standalone) return received ? "Hold Back to change pages. Turn the dial to test it." :
                    "Press a device key or try a virtual key. Hold Back to change pages.";
                if (!hands && !received) return "Press a device key to see its events.";
                return received ? "Turn the dial and check the event history." : "Press a device key or try a virtual key.";
            }
            if (keyPanel.standalone) return "Enable Key Input in Scene Settings.";
            if (current == Page.Device)
                return keys ? "Dial or Vol +/- to select. Confirm to use. Back to leave." :
                    "Point and pinch to select a control.";
            if (!hands) return keys ? "Press Back to cycle pages." : "Enable Hand Tracking or Key Input in Scene Settings to change pages.";
            if (current != Page.Hand) return string.Empty;

            var keyboard = NonNativeKeyboard.Instance;
            if (keyboard && keyboard.gameObject.scene == gameObject.scene && keyboard.isActiveAndEnabled)
                return "Select Enter to save the text or Close to cancel.";
            foreach (var target in handControls)
                if (target && target.isSelected) return "Release your hand to finish.";
            return "Point and pinch, or press a button with your fingertip.";
        }

        void UpdateHint()
        {
            string tip = switching ? string.Empty : PageTip();
            if (pageHint.text != tip) pageHint.text = tip;
        }

        void RefreshTabs()
        {
            UpdateHint();
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i].interactable = Available((Page)i);
                bool chosen = tabs[i].interactable && i == (int)requested;
                tabs[i].image.color = chosen ? new Color(.015f, .43f, .37f) : new Color(.095f, .17f, .255f);
                tabs[i].GetComponentInChildren<TMP_Text>(true).text = chosen && switching ? "Waiting..." : Titles[i];
            }
        }

        void Show(Page page, bool visible)
        {
            if (page == Page.Keys)
            {
                keyPanel.SetVisible(visible);
                return;
            }
            if (page == Page.Device)
            {
                if (visible && device == null)
                {
                    device = new G2DevicePanel((RectTransform)navigation.transform, space.summary.font, manager, settings);
                    TraceButtons(device.Root);
                }
                device?.SetVisible(visible);
                return;
            }
            var objects = page == Page.Hand ? handObjects : page == Page.Camera ? cameraObjects : spaceObjects;
            foreach (var item in objects) item.SetActive(visible);
            if (!visible) return;
            if (page == Page.Camera) TraceButtons(viewer);
            if (page == Page.Space) TraceButtons(space);
        }

        void TraceButtons(Component panel)
        {
            // Log stable control names only. Detector output and typed strings stay in the UI.
            foreach (var button in panel.GetComponentsInChildren<Button>(true))
            {
                if (!traced.Add(button)) continue;
                string action = button.name;
                button.onClick.AddListener(() => Debug.Log("[G2-Test] " + current + " control " + action));
            }
        }

        void Select(Page page)
        {
            if (paused || !isActiveAndEnabled || !Available(page) || page == requested || Time.unscaledTime - lastClick < .22f) return;
            lastClick = Time.unscaledTime;
            requested = page;
            switching = true;
            RefreshTabs();
            Debug.Log("[G2-Test] Requested " + requested);
        }

        void ChangePage()
        {
            // A map write must finish with its callbacks attached. Navigation stays available.
            if (current == Page.Space && space.isActiveAndEnabled && space.maps.IsBusy && requested != current)
                return;
            if (current != requested)
            {
                Show(current, false);
                if (current == Page.Camera || current == Page.Space)
                {
                    reuseAt = Time.unscaledTime + .7f;
                    reported.Clear();
                }
                current = requested;
            }
            if (requested == Page.Camera || requested == Page.Space)
            {
                if (Time.unscaledTime < reuseAt || manager.Geometry.Busy || XvSpatialMapManager.HasPendingOperation)
                    return;
            }
            Show(requested, true);
            switching = false;
            RefreshTabs();
            Debug.Log("[G2-Test] Page " + current);
        }

        void Update()
        {
            if (paused) return;
            if (switching) ChangePage();
            if (Time.unscaledTime < nextStatus) return;
            if (!switching && current == Page.Device) device?.Refresh();
            nextStatus = Time.unscaledTime + .5f;
            UpdateHint();
            if (keyPanel.standalone) return;
            if (!sdk)
            {
                sdk = SingrayG2Manager.Instance;
                if (sdk) sdk.CameraFrameArrived += Frame;
            }
            var geometry = manager.Geometry;
            int meshes = geometry.Meshes.Count, planes = geometry.Planes.Count;
            if (meshes == meshCount && planes == planeCount) return;
            meshCount = meshes;
            planeCount = planes;
            Debug.Log($"[G2-Test] Mesh blocks={meshes} planes={planes}");
        }

        void Frame(SingrayG2SensorStream stream, SingrayG2CameraFrame frame)
        {
            if (!frame.Texture || !reported.Add(stream)) return;
            Debug.Log($"[G2-Test] Frame {stream} {frame.Width}x{frame.Height} time={frame.Timestamp:F3}");
        }

        void OnApplicationPause(bool value)
        {
            paused = value;
            if (value) reported.Clear();
            Debug.Log("[G2-Test] " + (value ? "Pause" : "Resume"));
        }

        void OnDisable()
        {
            if (navigation) navigation.SetActive(false);
            if (keyPanel && keyPanel.keys)
            {
                keyPanel.keys.KeyClick -= NavigateWithKey;
                keyPanel.keys.KnobRotated -= TurnDial;
            }
            if (sdk) sdk.CameraFrameArrived -= Frame;
            sdk = null;
            Application.logMessageReceived -= CaptureLog;
            CloseLog();
        }

        void OnDestroy()
        {
            if (navigation) Destroy(navigation);
        }

        // Keep bounded, app-private traces on Android. No image, map, tag or keyboard contents.
        void CaptureLog(string message, string stack, LogType type)
        {
            if (!message.StartsWith("[G2-Test]", StringComparison.Ordinal) &&
                !message.StartsWith("[G2-Keyboard]", StringComparison.Ordinal)) return;
            try
            {
                if (log == null || log.BaseStream.Length >= 512 * 1024)
                {
                    CloseLog();
                    string folder = Application.isEditor
                        ? Path.Combine(Application.dataPath, "../Library") : Application.persistentDataPath;
                    string logPath = Path.Combine(folder, "G2-Test.log");
                    if (File.Exists(logPath) && new FileInfo(logPath).Length >= 512 * 1024)
                    {
                        File.Copy(logPath, logPath + ".1", true);
                        File.Delete(logPath);
                    }
                    log = File.AppendText(logPath);
                    log.AutoFlush = true;
                }
                log.WriteLine(DateTime.UtcNow.ToString("O") + " " + message);
            }
            catch (Exception e)
            {
                Application.logMessageReceived -= CaptureLog;
                CloseLog();
                Debug.LogWarning("[G2-Test] File logging unavailable: " + e.GetType().Name);
            }
        }

        void CloseLog()
        {
            try { log?.Dispose(); }
            catch (IOException) { }
            log = null;
        }
    }
}

namespace Singray.Samples
{
    // Lives under the hub's tracked canvas. The panel never starts a sensor or owns another input listener.
    internal sealed class G2DevicePanel
    {
        static readonly G2CalibrationKind[] Models = {
            G2CalibrationKind.Rgb480, G2CalibrationKind.Rgb720, G2CalibrationKind.Rgb1080,
            G2CalibrationKind.ToF, G2CalibrationKind.Fisheye, G2CalibrationKind.FisheyePdm,
            G2CalibrationKind.FisheyeSeucm, G2CalibrationKind.StereoDisplay
        };
        static readonly string[] ModelNames = {
            "RGB 480p", "RGB 720p", "RGB 1080p", "ToF", "Fisheye", "Fisheye PDM", "Fisheye SEUCM", "Stereo display"
        };
        static readonly Color Accent = new Color(.42f, .96f, .84f);
        static readonly Color Active = new Color(.015f, .43f, .37f);
        static readonly Color Normal = new Color(.11f, .26f, .35f);
        readonly List<Button> controls = new List<Button>();
        readonly G2SdkManager manager;
        readonly TMP_FontAsset font;
        readonly Button diagnostics, calibration, export, previousModel, nextModel, read, previous, next;
        readonly TMP_Text title, body, status, pageNumber;
        int model, focus, page = 1;
        bool calibrating;
        string notice;
        float noticeUntil;
        internal RectTransform Root { get; }

        internal G2DevicePanel(RectTransform parent, TMP_FontAsset font, G2SdkManager manager, G2SceneSettings settings)
        {
            this.manager = manager;
            this.font = font;
            Root = Place(parent, "G2 Device Panel", 0, -360, 1000, 570);
            Root.gameObject.SetActive(false);
            var background = Root.gameObject.AddComponent<Image>();
            background.color = new Color(.035f, .08f, .115f, .98f);
            background.raycastTarget = false;

            diagnostics = Control("Diagnostics", -355, 237, 250, () => Select(false));
            calibration = Control("Calibration", -90, 237, 250, () => Select(true));
            export = Control("Export JSON", 355, 237, 250, Export);
            previousModel = Control("Model -", -386, 166, 188, () => Pick(-1));
            nextModel = Control("Model +", 144, 166, 188, () => Pick(1));
            read = Control("Read", 368, 166, 224, Read);
            title = Label(Root, "Section", 0, 166, 950, 56, 28, Accent);
            title.fontStyle = FontStyles.Bold;
            body = Label(Root, "Details", 0, 10, 928, 249, 25, Color.white);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.enableWordWrapping = true;
            body.overflowMode = TextOverflowModes.Page;
            status = Label(Root, "Status", 0, -155, 940, 70, 23, Accent);
            status.enableWordWrapping = true;
            status.enableAutoSizing = true;
            status.fontSizeMin = 15;
            status.fontSizeMax = 23;
            previous = Control("Previous", -357, -237, 246, () => Turn(-1));
            pageNumber = Label(Root, "Page", 0, -237, 400, 60, 25, Color.white);
            next = Control("Next", 357, -237, 246, () => Turn(1));

            bool hasDiagnostics = !settings || settings.Allows(G2Feature.DeviceDiagnostics);
            bool hasCalibration = !settings || settings.Allows(G2Feature.Calibration);
            diagnostics.gameObject.SetActive(hasDiagnostics);
            calibration.gameObject.SetActive(hasCalibration);
            if (!hasDiagnostics) ((RectTransform)calibration.transform).anchoredPosition = new Vector2(-355, 237);
            var resolution = settings ? settings.rgbSize : manager.cameraOptions?.resolution;
            // Do not preselect a lower-resolution RGB profile for a 4K capture.
            model = resolution == G2RgbSize.UHD4K ? 3 : resolution == G2RgbSize.FullHD1080 ? 2 : 1;
            Select(!hasDiagnostics);
        }

        internal void SetVisible(bool visible)
        {
            Root.gameObject.SetActive(visible);
            if (!visible) return;
            page = 1;
            notice = null;
            Refresh();
        }

        void Select(bool useCalibration)
        {
            calibrating = useCalibration;
            page = 1;
            notice = null;
            diagnostics.image.color = calibrating ? Normal : Active;
            calibration.image.color = calibrating ? Active : Normal;
            previousModel.gameObject.SetActive(calibrating);
            nextModel.gameObject.SetActive(calibrating);
            read.gameObject.SetActive(calibrating);
            title.rectTransform.anchoredPosition = new Vector2(calibrating ? -121 : 0, 166);
            title.rectTransform.sizeDelta = new Vector2(calibrating ? 326 : 950, 56);
        }

        void Pick(int direction)
        {
            model = (model + Models.Length + direction) % Models.Length;
            page = 1;
            notice = null;
        }

        void Read()
        {
            if (!manager || manager.Calibration == null) return;
            page = 1;
            notice = null;
            if (!manager.Calibration.TryRead(Models[model])) Notify(manager.Calibration.Status);
        }

        void Export()
        {
            if (!manager) return;
            string path;
            if (calibrating)
            {
                var service = manager.Calibration;
                if (service == null || service.Kind != Models[model] || string.IsNullOrEmpty(service.Json)) return;
                if (!service.TryExport(out path)) { Notify(service.Status); return; }
            }
            else
            {
                var service = manager.Diagnostics;
                if (service == null) return;
                if (!service.TryExport(out path)) { Notify(service.Status); return; }
            }
            Notify("Saved to " + path);
        }

        void Notify(string text)
        {
            notice = text;
            noticeUntil = Time.unscaledTime + 10f;
        }

        void Turn(int direction)
        {
            page += direction;
            notice = null;
        }

        internal void Refresh()
        {
            if (!Root.gameObject.activeInHierarchy) return;
            string details, state;
            bool ready = manager && manager.isActiveAndEnabled;
            var cal = ready ? manager.Calibration : null;
            var diag = ready ? manager.Diagnostics : null;
            read.interactable = cal != null;
            if (calibrating)
            {
                title.text = ModelNames[model];
                bool hasReading = cal != null && cal.Kind == Models[model] && !string.IsNullOrEmpty(cal.Json);
                export.interactable = hasReading;
                details = hasReading ? string.Join("\n", cal.Lines) :
                    "Choose a model and select Read on G2.\n\n" +
                    "Use the model that matches the sensor image.\n" +
                    "4K capture has no calibration profile.";
                state = cal == null ? "Waiting for the SDK manager." :
                    hasReading ? cal.Summary : Application.isEditor ? "Device calibration requires G2." : "Read to enable JSON export.";
            }
            else
            {
                title.text = "Device diagnostics";
                export.interactable = diag != null;
                details = diag?.Lines == null ? "" : string.Join("\n", diag.Lines);
                state = diag == null ? "Waiting for the SDK manager." : diag.Status;
            }
            status.text = !string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil ? notice : state;
            // Paginate wrapped lines as well as explicit rows, so long records remain readable.
            if (body.text != details || body.havePropertiesChanged)
            {
                body.text = details;
                body.ForceMeshUpdate();
            }
            int count = Mathf.Max(1, body.textInfo.pageCount);
            page = Mathf.Clamp(page, 1, count);
            body.pageToDisplay = page;
            pageNumber.text = "Page " + page + " / " + count;
            previous.interactable = page > 1;
            next.interactable = page < count;
            if (!CanUse(controls[focus])) Move(1);
            Highlight();
        }

        bool CanUse(Button button) => button.isActiveAndEnabled && button.IsInteractable();

        void Move(int direction)
        {
            for (int i = 0; i < controls.Count; i++)
            {
                focus = (focus + controls.Count + direction) % controls.Count;
                if (CanUse(controls[focus])) return;
            }
        }

        internal void Step(int delta)
        {
            if (!Root.gameObject.activeInHierarchy || delta == 0) return;
            int direction = Math.Sign(delta);
            int moves = Math.Abs(Mathf.Clamp(delta, -controls.Count, controls.Count));
            while (moves-- > 0) Move(direction);
            Highlight();
        }

        void Highlight()
        {
            for (int i = 0; i < controls.Count; i++)
                controls[i].GetComponent<Outline>().enabled = i == focus && manager &&
                    manager.Keys && manager.Keys.isActiveAndEnabled;
        }

        internal void Activate()
        {
            var selected = controls[focus];
            if (CanUse(selected)) selected.onClick.Invoke();
        }

        Button Control(string name, float x, float y, float width, Action action)
        {
            var rect = Place(Root, name, x, y, width, 57);
            var face = rect.gameObject.AddComponent<Image>();
            face.color = Normal;
            var outline = rect.gameObject.AddComponent<Outline>();
            outline.effectDistance = new Vector2(3, -3);
            outline.effectColor = Accent;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            int index = controls.Count;
            controls.Add(button);
            button.onClick.AddListener(() =>
            {
                if (!CanUse(button) || !manager || !manager.isActiveAndEnabled) return;
                focus = index;
                action();
                Refresh();
            });
            Label(rect, "Label", 0, 0, width - 8, 52, 26, Color.white).text = name;
            return button;
        }

        TMP_Text Label(RectTransform parent, string name, float x, float y, float width, float height, float size, Color color)
        {
            var label = Place(parent, name, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = size;
            label.alignment = TextAlignmentOptions.Center;
            label.enableWordWrapping = false;
            label.richText = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            label.color = color;
            return label;
        }

        static RectTransform Place(RectTransform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = 5;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }
    }
}
