using System;
using System.Collections.Generic;
using System.Linq;
using Singray.Foundation;
using Singray.InputSystem;
using Singray.InputSystem.Internal;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace Singray.Samples
{
    /// <summary>World-space input monitor. The scene's single SDK listener remains active on every page.</summary>
    [DisallowMultipleComponent]
    public sealed class G2KeyPanel : MonoBehaviour
    {
        public SingrayKeyInput keys;
        public Camera eye;
        public bool standalone;

        public bool IsVisible => panel && panel.activeSelf;
        public string LastEvent { get; private set; } = "Waiting for input";
        public string LastRaw { get; private set; } = "Waiting for a packet";
        public int EventCount { get; private set; }
        public int RawCount { get; private set; }
        public int BoundClicks { get; private set; }
        public SingrayKeyCode LastBoundKey { get; private set; }

        static readonly SingrayKeyCode[] Codes = {
            SingrayKeyCode.Confirm, SingrayKeyCode.Back, SingrayKeyCode.VolumeUp,
            SingrayKeyCode.VolumeDown, SingrayKeyCode.KnobButton, SingrayKeyCode.Adjustment
        };
        static readonly string[] Labels = { "Confirm", "Back", "Volume Up", "Volume Down", "Knob Button", "Adjustment" };
        static readonly Color Ink = new Color(.035f, .08f, .115f, .97f);
        static readonly Color Accent = new Color(.43f, .94f, .85f);
        readonly List<string> history = new List<string>(5);
        readonly List<VirtualKey> pads = new List<VirtualKey>();
        readonly KeyStateProcessor dial = new KeyStateProcessor();
        SingrayKeyMappingProfile virtualMap;
        GameObject panel;
        TMP_Text connection, held, packets, recent;
        long stamp;
        bool paused, dirty;
        bool? listening;
        string SdkSource => keys && keys.IsSimulation ? "SDK Sim" : "Device";

        void Awake()
        {
            if (!eye || !keys)
            {
                Debug.LogError("[G2-Test] Keys require the rig camera and the scene SDK key listener.", this);
                enabled = false;
                return;
            }
            // The two extra types belong only to the virtual pad. No hardware mapping is assumed.
            virtualMap = ScriptableObject.CreateInstance<SingrayKeyMappingProfile>();
            virtualMap.hideFlags = HideFlags.DontSave;
            var bindings = new List<SingrayKeyMappingProfile.Binding>(virtualMap.bindings) {
                new SingrayKeyMappingProfile.Binding(10001, SingrayKeyCode.KnobButton),
                new SingrayKeyMappingProfile.Binding(10002, SingrayKeyCode.Adjustment)
            };
            virtualMap.bindings = bindings.ToArray();
            dial.Configure(virtualMap);
            dial.KnobEvent += value => RecordKnob("Virtual", value.Steps);
            BuildView();
            SetVisible(standalone);
        }

        void OnEnable()
        {
            if (keys) keys.RawEvent += OnRaw;
            if (panel) panel.SetActive(showOnEnable);
            dirty = true;
        }

        bool showOnEnable;
        public void SetVisible(bool visible)
        {
            showOnEnable = visible;
            if (!panel) return;
            if (!visible) CancelVirtualKeys();
            panel.SetActive(visible && isActiveAndEnabled);
            dirty = true;
        }

        void OnDisable()
        {
            if (keys) keys.RawEvent -= OnRaw;
            CancelVirtualKeys();
            if (panel) panel.SetActive(false);
        }

        void OnDestroy()
        {
            if (panel) Destroy(panel);
            if (virtualMap) Destroy(virtualMap);
        }

        void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused) CancelVirtualKeys();
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused) CancelVirtualKeys();
        }

        void CancelVirtualKeys()
        {
            foreach (var pad in pads) pad.Cancel();
        }

        // Wired in the example scene as dynamic Inspector events. Dedicated click slots only update
        // the binding readout, so a generic click never creates two event history entries.
        public void OnSdkKey(SingrayKeyEvent value)
        {
            if (isActiveAndEnabled) RecordKey(SdkSource, value);
        }
        public void OnSdkKnob(int steps)
        {
            if (isActiveAndEnabled) RecordKnob(SdkSource, steps);
        }
        public void OnConfirmClick() => Bound(SingrayKeyCode.Confirm);
        public void OnBackClick() => Bound(SingrayKeyCode.Back);
        public void OnVolumeUpClick() => Bound(SingrayKeyCode.VolumeUp);
        public void OnVolumeDownClick() => Bound(SingrayKeyCode.VolumeDown);
        public void OnKnobButtonClick() => Bound(SingrayKeyCode.KnobButton);
        public void OnAdjustmentClick() => Bound(SingrayKeyCode.Adjustment);
        void Bound(SingrayKeyCode key)
        {
            if (!isActiveAndEnabled) return;
            LastBoundKey = key;
            ++BoundClicks;
            dirty = true;
        }

        void OnRaw(SingrayRawInputEvent raw) => RecordRaw(SdkSource, raw.Type, raw.State);

        void RecordRaw(string source, int type, int state)
        {
            LastRaw = source + "   type " + type + "   state " + state;
            ++RawCount;
            dirty = true;
            Debug.Log("[G2-Test] Keys " + source + " raw type=" + type + " state=" + state, this);
        }

        void RecordKey(string source, SingrayKeyEvent value)
        {
            string duration = value.Action == SingrayKeyAction.Down ? "" : "   " + value.HeldSeconds.ToString("0.000") + " s";
            Record(source + "   " + value.Key + "   " + value.Action + duration);
        }

        void RecordKnob(string source, int steps) => Record(source + "   Knob   " + steps.ToString("+0;-0;0"));

        void Record(string text)
        {
            LastEvent = text;
            ++EventCount;
            if (history.Count == 5) history.RemoveAt(history.Count - 1);
            history.Insert(0, EventCount.ToString() + "    " + text);
            dirty = true;
            Debug.Log("[G2-Test] Keys " + text, this);
        }

        void LateUpdate()
        {
            if (!IsVisible) return;
            bool active = keys && keys.IsListening;
            if (!dirty && listening == active) return;
            dirty = false;
            listening = active;
            connection.text = SdkSource + (active ? "   /   Listening" : "   /   Waiting for input service");
            string sdkHeld = string.Join(", ", Codes.Where(key => keys && keys.IsPressed(key)).Select(key => key.ToString()));
            string uiHeld = string.Join(", ", pads.Where(pad => pad.IsHeld).Select(pad => pad.Key.ToString()));
            held.text = "Held    " + SdkSource + ": " + (sdkHeld.Length == 0 ? "-" : sdkHeld) +
                "     Virtual: " + (uiHeld.Length == 0 ? "-" : uiHeld);
            packets.text = "Raw #" + RawCount + "    " + LastRaw +
                (BoundClicks > 0 ? "       SDK click binding: " + LastBoundKey + " (" + BoundClicks + ")" : "");
            recent.text = history.Count == 0 ? "Waiting for key or rotary events" : string.Join("\n", history);
        }

        void BuildView()
        {
            panel = new GameObject("G2 Key Panel", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster),
                typeof(TrackedDeviceGraphicRaycaster));
            panel.layer = 5;
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eye;
            var rect = (RectTransform)panel.transform;
            rect.SetParent(eye.transform, false);
            rect.sizeDelta = new Vector2(1000, 560);
            rect.localScale = Vector3.one * .00078f;
            rect.localPosition = new Vector3(0, -.02f, 1.45f);
            var background = panel.AddComponent<Image>();
            background.color = Ink;
            background.raycastTarget = false;
            Text(rect, "Keys", -290, 235, 360, 52, 38, Accent, "Key input");
            connection = Text(rect, "Connection", 183, 235, 570, 50, 26, Color.white, "");
            Text(rect, "Controls", 0, 181, 940, 32, 23, Accent, "Virtual keys");
            for (int i = 0; i < Labels.Length + 2; ++i)
            {
                string label = i < Labels.Length ? Labels[i] : i == Labels.Length ? "Knob -" : "Knob +";
                var button = MakeButton(rect, label, -352.5f + (i % 4) * 235, 126 - (i / 4) * 63);
                if (i < Labels.Length)
                {
                    var pad = new VirtualKey(this, Codes[i], button);
                    pads.Add(pad);
                }
                else
                {
                    int direction = i == Labels.Length ? -1 : 1;
                    button.onClick.AddListener(() => Rotate(direction));
                }
            }
            held = Text(rect, "Held", 0, 8, 940, 40, 23, Color.white, "");
            packets = Text(rect, "Raw", 0, -36, 940, 36, 22, Accent, "");
            recent = Text(rect, "History", 0, -145, 940, 157, 24, Color.white, "");
            recent.alignment = TextAlignmentOptions.TopLeft;
            Text(rect, "Mapping note", 0, -247, 940, 35, 21, Accent,
                "Device Knob Button and Adjustment need matching hardware key bindings.");
        }

        static RectTransform Place(string name, RectTransform parent, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = 5;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        static TMP_Text Text(RectTransform parent, string name, float x, float y, float width, float height,
            float size, Color color, string text)
        {
            var label = Place(name, parent, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.fontSize = size;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            label.color = color;
            label.text = text;
            return label;
        }

        static Button MakeButton(RectTransform parent, string name, float x, float y)
        {
            var rect = Place("Virtual " + name, parent, x, y, 219, 52);
            var face = rect.gameObject.AddComponent<Image>();
            face.color = new Color(.11f, .29f, .37f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            var label = Text(rect, "Label", 0, 0, 215, 50, 29, Color.white, name);
            label.alignment = TextAlignmentOptions.Center;
            return button;
        }

        bool AcceptsPointer => isActiveAndEnabled && IsVisible && !paused;

        void Inject(KeyStateProcessor processor, int type, int state)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            stamp = Math.Max(stamp + 1, (long)(now * 1000000d));
            RecordRaw("Virtual", type, state);
            processor.Process(new XvEvent { type = type, state = state, hostTimestamp = now, edgeTimestampUs = stamp }, now);
        }

        void Rotate(int direction)
        {
            if (AcceptsPointer)
                Inject(dial, virtualMap.knobType, direction > 0 ? virtualMap.clockwiseState : virtualMap.anticlockwiseState);
        }

        // Separate per-key processors allow cancellation of one ray without releasing another ray
        // or cancelling physical keys. No simulated packet is sent to the hardware event stream.
        sealed class VirtualKey
        {
            readonly G2KeyPanel panel;
            readonly KeyStateProcessor processor = new KeyStateProcessor();
            readonly int type;
            int? pointer;
            public SingrayKeyCode Key { get; }
            public bool IsHeld => processor.IsPressed(Key);

            public VirtualKey(G2KeyPanel panel, SingrayKeyCode key, Button button)
            {
                this.panel = panel;
                Key = key;
                var map = panel.virtualMap;
                type = Array.Find(map.bindings, b => b.key == key).rawType;
                processor.Configure(map);
                processor.KeyEvent += value => panel.RecordKey("Virtual", value);
                var trigger = button.gameObject.AddComponent<EventTrigger>();
                Add(trigger, EventTriggerType.PointerDown, data =>
                {
                    if (!(data is PointerEventData e) || e.button != PointerEventData.InputButton.Left ||
                        pointer.HasValue || !panel.AcceptsPointer) return;
                    pointer = e.pointerId;
                    panel.Inject(processor, type, map.downState);
                });
                Add(trigger, EventTriggerType.PointerUp, data =>
                {
                    if (!(data is PointerEventData e) || e.button != PointerEventData.InputButton.Left ||
                        pointer != e.pointerId) return;
                    pointer = null;
                    panel.Inject(processor, type, map.upState);
                });
                Add(trigger, EventTriggerType.PointerExit, data =>
                {
                    if (data is PointerEventData e && pointer == e.pointerId) Cancel();
                });
                Add(trigger, EventTriggerType.Cancel, data => Cancel());
                Add(trigger, EventTriggerType.Submit, data =>
                {
                    if (pointer.HasValue || !panel.AcceptsPointer) return;
                    panel.Inject(processor, type, map.downState);
                    if (panel.AcceptsPointer && IsHeld) panel.Inject(processor, type, map.upState);
                });
            }

            static void Add(EventTrigger trigger, EventTriggerType type, UnityEngine.Events.UnityAction<BaseEventData> callback)
            {
                var entry = new EventTrigger.Entry { eventID = type };
                entry.callback.AddListener(callback);
                trigger.triggers.Add(entry);
            }

            public void Cancel()
            {
                pointer = null;
                if (IsHeld) processor.Cancel(Time.realtimeSinceStartupAsDouble);
            }
        }
    }
}
