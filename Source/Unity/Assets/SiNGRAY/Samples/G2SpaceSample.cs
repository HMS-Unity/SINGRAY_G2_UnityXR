using System;
using System.IO;
using Singray.Foundation;
using Singray.G2;
using Singray.InputSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Singray.Samples
{
    // The panel owns its detector and map service. It only observes the rig's key events.
    public sealed class G2SpaceSample : MonoBehaviour, IG2SensorPanel
    {
        public bool UsesSpatialTools => true;
        public Camera eye;
        public SingrayKeyInput keys;
        public XvTagRecognizerManager tags;
        public XvSpatialMapManager maps;
        public XvStaticGestureManager hands;
        public Transform outline, pin;
        public Button[] controls;
        public TMP_Text[] lines;
        public RectTransform body;
        public TMP_Text foldLabel, sizeLabel, summary;
        readonly float[] widths = { .16f, .08f, .10f, .12f, .20f };
        int count;
        G2SceneSettings settings;
        bool qrWidthSelected = true;
        float qrWidth, aprilWidth;
        readonly G2QrDepth depth=new G2QrDepth();
        bool autoSelected;
        float switchAfter;
        bool overlay=true, showHands=true, showKeys=true, info=true, mapVisible=true, folded;
        long sequence, poseBefore;
        float lastSeen=-10, refresh, confirmUntil, lastClick=-1;
        string result="Select a detector", keyText="Press a device key", previous="", message="Look around, then select Save.", pending, loading;
        const string Slot="G2.Space.Latest";
        [Serializable] class Snapshot { public string file; public Vector3 point; }
        Snapshot latest, saving;
        bool matching, located;
        string device;
        G2Feature? scanMode;
        [SerializeField] Button meshButton;
        [SerializeField] Button planeButton;
        G2SdkManager Manager => keys ? keys.GetComponent<G2SdkManager>() : null;
        bool WaitingForStop => Manager && Manager.Geometry != null && Manager.Geometry.Draining;
        bool Allows(G2Feature feature) => !settings || settings.Allows(feature);

        bool ControlAllowed(int index)
        {
            switch (index)
            {
                case 0: return Allows(G2Feature.QrCode);
                case 1: case 2: return Allows(G2Feature.AprilTag);
                case 3: case 4: return Allows(G2Feature.QrCode) || Allows(G2Feature.AprilTag);
                case 5: case 6: case 7: return Allows(G2Feature.SpatialMap);
                case 8: return Allows(G2Feature.StaticGesture) && Allows(G2Feature.HandTracking);
                case 9: return Allows(G2Feature.KeyInput);
                case 12: return Allows(G2Feature.QrCode) && Allows(G2Feature.Rgbd);
                default: return true;
            }
        }

        void SelectWidth(bool qr)
        {
            qrWidthSelected = qr;
            float width = qr ? qrWidth : aprilWidth;
            if (tags.RecognizerMode != RecognizerMode.None && !Mathf.Approximately((float)tags.Size, width))
                tags.StopTagDetector();
            tags.Size = width;
            ShowWidth();
        }

        void ShowWidth() => sizeLabel.text = ((float)tags.Size * 100).ToString("0.##",
            System.Globalization.CultureInfo.InvariantCulture) + " cm";

        // Scenes from older packages may only have the Fold button in the header.
        Button GetLegacyScanButton(string title, float x)
        {
            var fold = controls[11];
            var header = fold.transform.parent;
            var existing = header.Find(title);
            if (existing && existing.TryGetComponent<Button>(out var button)) return button;

            button = Instantiate(fold, header, false);
            button.name = title;
            button.onClick = new Button.ButtonClickedEvent();
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(x, rect.anchoredPosition.y);
            button.GetComponentInChildren<TMP_Text>().text = title;
            return button;
        }

        void ToggleScan(G2Feature feature)
        {
            var manager = Manager;
            float now = Time.unscaledTime;
            if (!Allows(feature) || suspended || !isActiveAndEnabled || manager != G2SdkManager.Active || !manager ||
                !manager.HasSpatialPanel || now < switchAfter || now - lastClick < .23f ||
                loading != null || maps.IsBusy || matching) return;
            lastClick = now;
            confirmUntil = 0;
            StopDetector();
            scanMode = scanMode == feature ? (G2Feature?)null : feature;
            manager.SelectPanelScan(scanMode);
            switchAfter = now + .65f;
            refresh = 0;
        }

        void StopScan()
        {
            if (Manager) Manager.SelectPanelScan(null);
            scanMode = null;
            refresh = 0;
        }

        void Awake()
        {
            settings = keys.GetComponent<G2SceneSettings>();
            qrWidth = settings ? settings.qrWidthMeters : widths[0];
            aprilWidth = settings ? settings.aprilTagWidthMeters : widths[0];
            mapVisible = ControlAllowed(5);
            showHands = ControlAllowed(8);
            showKeys = ControlAllowed(9);
            hands.enabled = showHands;
            if (!meshButton || !planeButton)
            {
                var label = summary.rectTransform;
                label.anchoredPosition = new Vector2(-142, label.anchoredPosition.y);
                label.sizeDelta = new Vector2(290, label.sizeDelta.y);
                summary.enableAutoSizing = true;
                summary.fontSizeMin = 17;
                summary.fontSizeMax = 25;
                if (!meshButton) meshButton = GetLegacyScanButton("Mesh", 90);
                if (!planeButton) planeButton = GetLegacyScanButton("Plane", 248);
            }
            meshButton.onClick.AddListener(() => ToggleScan(G2Feature.MeshScan));
            planeButton.onClick.AddListener(() => ToggleScan(G2Feature.PlaneDetection));
            device=SystemInfo.deviceModel+"   /   "+SystemInfo.graphicsDeviceName;
            try
            {
                var stored=JsonUtility.FromJson<Snapshot>(PlayerPrefs.GetString(Slot,"{}"));
                if(stored!=null && !string.IsNullOrEmpty(stored.file) &&
                   System.Text.RegularExpressions.Regex.IsMatch(stored.file,@"^[0-9]+_map\.bin$") &&
                   Finite(stored.point.sqrMagnitude) && Exists(Path.Combine(Application.persistentDataPath,stored.file)))
                { latest=stored; message="Select Load to revisit the saved map."; }
            }
            catch(Exception e){ message="Index unavailable: "+e.GetType().Name; }
            for(int i=0;i<controls.Length;i++)
            {
                int action=i;
                controls[i].onClick.AddListener(()=>Press(action));
            }
            SelectWidth(Allows(G2Feature.QrCode));
            for (int i = 0; i < controls.Length; ++i) controls[i].interactable = ControlAllowed(i);
            meshButton.interactable = Allows(G2Feature.MeshScan);
            planeButton.interactable = Allows(G2Feature.PlaneDetection);
            ClearTag();
        }
        bool suspended,saveInterrupted;
        void OnEnable()
        {
            tags.OnDetectedAprilTagEvent.AddListener(Receive);
            keys.KeyDown+=Key; keys.KeyUp+=Key; keys.KeyClick+=Key; keys.KeyCancelled+=Key; keys.KnobRotated+=Turn;
            XvSpatialMapManager.onMapSaveCompleteEvent.AddListener(Saved);
            XvSpatialMapManager.onMapLoadCompleteEvent.AddListener(Loaded);
        }
        void OnDisable()
        {
            tags.OnDetectedAprilTagEvent.RemoveListener(Receive);
            keys.KeyDown-=Key; keys.KeyUp-=Key; keys.KeyClick-=Key; keys.KeyCancelled-=Key; keys.KnobRotated-=Turn;
            XvSpatialMapManager.onMapSaveCompleteEvent.RemoveListener(Saved);
            XvSpatialMapManager.onMapLoadCompleteEvent.RemoveListener(Loaded);
            InterruptTracking();
            pending=null;saving=null;
        }
        void OnApplicationPause(bool paused)
        {
            suspended=paused;
            if(paused)InterruptTracking();
        }
        void InterruptTracking()
        {
            confirmUntil=0;
            if(pending!=null)saveInterrupted=true;
            if(loading!=null || located || matching || pending!=null)
                message="Interrupted. Reload to verify position";
            located=matching=false;loading=null;
            if(pin)pin.gameObject.SetActive(false);
            StopDetector();
            StopScan();
        }
        void Key(SingrayKeyEvent e) => Record(e.Key+" "+e.Action);
        void Turn(SingrayKnobEvent e) => Record("Dial "+e.Steps);
        void Record(string value)
        {
            if(suspended || !showKeys || !ControlAllowed(9))return;
            previous=count==0?"":keyText;
            keyText=value; count++;
        }
        void Press(int i)
        {
            if(suspended || !isActiveAndEnabled || !ControlAllowed(i))return;
            float now=Time.unscaledTime;
            if(now-lastClick<.23f)return;
            lastClick=now;
            if(i!=7)confirmUntil=0;
            if((i<=4||i==12) && loading!=null && !matching)return;
            if((i<3||i==12||i==4)&&now<switchAfter)return;
            if ((i < 3 || i == 12 || i == 4 || i == 6 || i == 7) && (scanMode.HasValue || WaitingForStop)) return;
            if(i==12)
            {
                bool stop=autoSelected&&depth.Active;
                StopDetector();
                if(!stop){autoSelected=true;depth.Start();}
                switchAfter=now+.65f;
            }
            else if(i<3)
            {
                if(autoSelected)StopDetector();
                switchAfter=now+.65f;
                var mode=(RecognizerMode)(i+1);
                if(tags.RecognizerMode==mode)StopDetector();
                else
                {
                    ClearTag();
                    if (settings) SelectWidth(i == 0);
                    tags.StartTagDetector(mode);
                }
            }
            else switch(i)
            {
                case 3: overlay=!overlay; if(!overlay)outline.gameObject.SetActive(false); break;
                case 4:
                    if(autoSelected)return;
                    int next = (Array.FindIndex(widths, w => Mathf.Approximately(w, (float)tags.Size)) + 1) % widths.Length;
                    ClearTag(); tags.Size=widths[next];
                    if (qrWidthSelected) qrWidth = widths[next]; else aprilWidth = widths[next];
                    ShowWidth(); break;
                case 5: mapVisible=!mapVisible; break;
                case 6: Save(); break;
                case 7:
                    if(latest==null || maps.IsBusy)break;
                    if(now>=confirmUntil)confirmUntil=now+5;
                    else { confirmUntil=0; Load(); }
                    break;
                case 8: showHands=!showHands; hands.enabled=showHands; break;
                case 9: showKeys=!showKeys; count=0; keyText="Press a device key"; previous=""; break;
                case 10: info=!info; break;
                case 11:
                    folded=!folded; body.gameObject.SetActive(!folded);
                    foldLabel.text=folded?"Expand":"Fold"; break;
            }
            refresh=0;
        }
        void ClearTag()
        {
            outline.gameObject.SetActive(false);
            result="Searching"; sequence=0; lastSeen=-10;
        }
        void StopDetector()
        {
            autoSelected=false;
            try {depth.Stop();}catch(Exception error){Debug.LogException(error);}
            try {if(tags)tags.StopTagDetector();}catch(Exception error){Debug.LogException(error);}
            if(outline)ClearTag();
        }
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        void Receive(TagDetection[] batch)
        {
            if(suspended||autoSelected||!tags.TryGetFrameDelivery(out long seq,out double age)||seq==sequence||age>.5)return;
            sequence=seq;
            Display(batch,Time.unscaledTime-(float)age);
        }
        void Display(TagDetection[] batch,float time)
        {
            outline.gameObject.SetActive(false);
            TagDetection best=null;
            if(batch!=null)foreach(var t in batch)
                if(t!=null && Finite(t.confidence) && t.confidence>=tags.Confidence &&
                    (best==null || t.confidence>best.confidence))best=t;
            if(best==null){result="Searching";return;}
            lastSeen=time;
            bool qr=tags.RecognizerMode==RecognizerMode.RGB_QRCode;
            string value=qr?XvAprilTag.QrText(best.qrcode):"ID "+best.id;
            value=System.Text.RegularExpressions.Regex.Replace(value??"",@"[^\x20-\x7E]","?");
            if(value.Length>42)value=value.Substring(0,39)+"...";
            result=qr?"Fixed   /   "+value:value+"   /   confidence "+best.confidence.ToString("F2");
            var q=best.quaternion;
            if(!Finite(best.translation.sqrMagnitude)||best.translation.sqrMagnitude<1e-8f||
               !Finite(q.sqrMagnitude)||q.sqrMagnitude<1e-7f)return;
            outline.localPosition=best.translation;
            outline.localRotation=new Quaternion(q.x,q.y,q.z,q.w).normalized;
            outline.localScale=Vector3.one*(float)tags.Size;
            if(qr)result="Fixed "+(tags.Size*100).ToString("F0")+" cm   /   "+value;
            if(!qr)result+="   /   "+Vector3.Distance(eye.transform.position,outline.position).ToString("F2")+" m";
            outline.gameObject.SetActive(overlay);
        }
        static bool Exists(string path)=>File.Exists(path)&&new FileInfo(path).Length>0;
        static long PoseTime()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Vector3 p=default,r=default; long t=0;
            if(API.xslam_ready()&&API.xslam_get_6dof(ref p,ref r,ref t))return t;
#endif
            return 0;
        }
        void Save()
        {
            if(maps.IsBusy||matching||!mapVisible)return;
            if(PoseTime()<=0){message="Waiting for head tracking";return;}
            var point=pin.parent.InverseTransformPoint(eye.transform.position+eye.transform.forward*1.25f);
            try
            {
                saveInterrupted=false;
                pending=maps.SaveSlamMap();
                if(string.IsNullOrEmpty(pending)){message=maps.OperationStatus;return;}
                saving=new Snapshot{file=Path.GetFileName(pending),point=point};
            }
            catch(Exception e){message="Save failed: "+e.GetType().Name;}
        }
        void Saved(int status,int quality)
        {
            if(pending==null||maps.CompletedSavePath!=pending||saving==null)return;
            var path=pending; pending=null;
            try
            {
                if(!Exists(path)){message="Empty map. Status "+status;return;}
                PlayerPrefs.SetString(Slot,JsonUtility.ToJson(saving)); PlayerPrefs.Save();
                latest=saving; saving=null;
                if(saveInterrupted||suspended){located=false;message="File ready. Reload to verify position";return;}
                pin.localPosition=latest.point; located=true;
                message="File ready   /   status "+status+"   /   quality "+quality;
            }
            catch(Exception e){message="Index failed: "+e.GetType().Name;}
        }
        void Load()
        {
            if(!mapVisible||maps.IsBusy||latest==null)return;
            located=matching=false; pin.gameObject.SetActive(false);
            StopDetector();
            try
            {
                loading=Path.Combine(Application.persistentDataPath,latest.file);
                poseBefore=PoseTime();
                maps.LoadSlamMap(loading);
                if(!maps.IsBusy){loading=null; message=maps.OperationStatus;}
            }
            catch(Exception e){loading=null; message="Load failed: "+e.GetType().Name;}
        }
        void Loaded(int quality)
        {
            if(loading==null||maps.CompletedLoadPath!=loading)return;
            matching=true;
            message="Loaded Q"+quality+"   /   Look around to match";
        }
        static bool CanRestore(string path,string source,int revision,float score,long before,long current)
            =>!string.IsNullOrEmpty(path)&&source==path&&revision>0&&Finite(score)&&score>0&&current>0&&current>before;
        string Gesture(HandType hand)
        {
            if(!XvXRInput.TryCopyNativeHand(hand==HandType.Left,Array.Empty<Pose>(),out long stamp,null,out _))return "--";
            long age=System.Diagnostics.Stopwatch.GetTimestamp()-stamp;
            if(age<0 || age>System.Diagnostics.Stopwatch.Frequency/5)return "--";
            var state=hands.GetCurrentStaticGesture(hand);
            return state==StaticGestureStatus.UNKONOW?"--":state.ToString();
        }

        string IdleScanTip()
        {
            if (Allows(G2Feature.QrCode))
                return ControlAllowed(12) ? "Choose QR Fixed for a known edge or QR Auto to estimate it." :
                    "Select QR Fixed and set the printed edge length.";
            if (Allows(G2Feature.AprilTag)) return "Select RGB tag or Fisheye tag and set the printed edge length.";
            if (Allows(G2Feature.MeshScan)) return "Select Mesh to scan nearby surfaces.";
            if (Allows(G2Feature.PlaneDetection)) return "Select Plane and look at a flat surface.";
            return "Scanning is off in Scene Settings.";
        }

        string ScanTip(RecognizerMode mode, float now)
        {
            if (scanMode == G2Feature.MeshScan)
                return Manager.Geometry.Meshes.Count == 0 ? "Look around slowly" : "Tap Mesh to stop";
            if (scanMode == G2Feature.PlaneDetection)
                return Manager.Geometry.Planes.Count == 0 ? "Aim at a flat surface" : "Tap Plane to stop";
            if (autoSelected && depth.Active) return depth.Valid ? "Tap QR Auto to stop" : "Hold the code steady";
            if (mode != RecognizerMode.None) return now - lastSeen > .5f ? "Show all four corners" : "Keep the tag in view";
            return "Spatial tools";
        }

        void Update()
        {
            float now=Time.unscaledTime;
            if(suspended)return;
            if (scanMode.HasValue && (!Manager || Manager != G2SdkManager.Active)) StopScan();
            depth.Tick();
            if(autoSelected)
            {
                outline.gameObject.SetActive(depth.Valid&&overlay);
                if(depth.Valid)
                {
                    outline.localPosition=depth.Pose.Center;
                    outline.localRotation=depth.Pose.Rotation;
                    outline.localScale=Vector3.one*depth.Pose.Width;
                }
            }
            else if(now-lastSeen>.5f){outline.gameObject.SetActive(false);result="Searching";}
            if(now<refresh)return;
            refresh=now+.1f;
            var mode=tags.RecognizerMode;
            if(!maps.IsBusy && loading!=null)
            {
                if(!matching){message=maps.OperationStatus;loading=null;}
                else if(CanRestore(loading,maps.LocalizationPath,maps.LocalizationRevision,maps.LocalizationScore,poseBefore,PoseTime()))
                {
                    pin.localPosition=latest.point;located=true;matching=false;loading=null;
                    message="Match "+maps.LocalizationScore.ToString("F3")+"   /   Check orange pin";
                }
            }
            pin.gameObject.SetActive(located&&mapVisible);
            string scan=mode==RecognizerMode.None?IdleScanTip():tags.IsStarting?"Starting detector":result;
            if(autoSelected)
            {
                string value=System.Text.RegularExpressions.Regex.Replace(depth.Text??"",@"[^\x20-\x7E]","?");
                scan=depth.Status+(value.Length==0?"":"   /   "+value.Substring(0,Math.Min(22,value.Length)));
            }
            bool busyScan = scanMode.HasValue || WaitingForStop;
            if (meshButton && planeButton)
            {
                var manager = Manager;
                bool ready = manager && manager == G2SdkManager.Active && manager.HasSpatialPanel && now >= switchAfter &&
                    loading == null && !matching && !maps.IsBusy;
                meshButton.interactable = ready && Allows(G2Feature.MeshScan);
                planeButton.interactable = ready && Allows(G2Feature.PlaneDetection);
                var activeTint = new Color(.02f,.43f,.4f);
                var idleTint = new Color(.14f,.23f,.33f);
                meshButton.image.color = scanMode == G2Feature.MeshScan ? activeTint : idleTint;
                planeButton.image.color = scanMode == G2Feature.PlaneDetection ? activeTint : idleTint;
                if (scanMode.HasValue && manager)
                {
                    bool mesh = scanMode == G2Feature.MeshScan;
                    string amount = mesh ? manager.Geometry.Meshes.Count + " blocks" : manager.Geometry.Planes.Count + " planes";
                    scan = (mesh ? "Mesh" : "Plane") + "   /   " + manager.Status(scanMode.Value) + "   /   " + amount;
                }
                else if (WaitingForStop) scan = "Waiting for scan stop";
            }
            controls[12].image.color=autoSelected&&depth.Active?new Color(.02f,.43f,.4f):new Color(.14f,.23f,.33f);
            controls[12].interactable=ControlAllowed(12)&&!busyScan&&now>=switchAfter&&(loading==null||matching);
            string map=maps.IsBusy?maps.OperationStatus:confirmUntil>now?"Tap Load again to reset tracking":message;
            lines[0].text=scan;
            lines[1].text=mapVisible?map:"Map hidden";
            lines[2].text=showHands?"Left   "+Gesture(HandType.Left)+"      Right   "+Gesture(HandType.Right):"Hands off";
            lines[3].text=showKeys?(keys.IsListening?"":"Offline  ")+count+"   "+previous+"   "+keyText:"Keys off";
            lines[4].text=info?device+"   /   SDK "+(SingrayG2Manager.Instance.IsSdkReady?"ready":"waiting"):"Device info off";
            summary.text=busyScan && folded ? scan : folded?(maps.IsBusy||matching?map:(autoSelected||mode!=RecognizerMode.None)?scan:mapVisible?map:lines[2].text):ScanTip(mode, now);
            for(int i=0;i<11;i++)
            {
                bool active=i<3?(int)mode==i+1:i==3?overlay:i==5?mapVisible:i==8?showHands:i==9?showKeys:i==10?info:false;
                controls[i].image.color=active?new Color(.02f,.43f,.4f):new Color(.14f,.23f,.33f);
                if (!ControlAllowed(i) || busyScan && (i <= 4 || i == 6 || i == 7))
                {
                    controls[i].interactable = false;
                    continue;
                }
                controls[i].interactable=((i<3||i==4)&&now<switchAfter)||i==4&&autoSelected?false:i==6?mapVisible&&!maps.IsBusy&&!matching:
                    i==7?mapVisible&&!maps.IsBusy&&latest!=null:i<=4?loading==null||matching:true;
            }
        }
    }
}

