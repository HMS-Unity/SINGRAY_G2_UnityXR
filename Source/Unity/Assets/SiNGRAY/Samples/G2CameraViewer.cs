using System;
using Singray.G2;
using Singray.Foundation;
using UnityEngine.Rendering;
using Singray.InputSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Singray.Samples
{
    /// <summary>Independent views with shared sensor ownership. The SDK owns texture memory.</summary>
    public sealed class G2CameraViewer : MonoBehaviour, IG2SensorPanel
    {
        public bool UsesSpatialTools => false;
        internal bool InHub { get; set; }
        [SerializeField] private SingrayKeyInput keys;
        [SerializeField] private RawImage preview;
        [SerializeField] private TMP_Text title, status, info, hint;
        [SerializeField] private Button[] buttons;
        [SerializeField] private RectTransform legend;
        [SerializeField] private XvMRVideoCaptureManager composite;
        [SerializeField] private Transform referenceCube;
        private const int Fisheye = 4;
        private static readonly SingrayG2RgbResolution[] Sizes =
        {
            SingrayG2RgbResolution.R1280x720, SingrayG2RgbResolution.R1920x1080,
            SingrayG2RgbResolution.R3840x2160
        };
        private static readonly string[] Labels = { "720p  1280x720","1080p  1920x1080","4K  3840x2160" };
        [SerializeField] private Button previousSize, nextSize;
        [SerializeField] private TMP_Text requestedSize, help;
        [SerializeField] private GameObject resolutionControls, grid;
        [SerializeField] private Button[] tiles;
        [SerializeField] private RawImage[] feeds;
        [SerializeField] private TMP_Text[] captions;
        private readonly G2FisheyeChannel[] readers = new G2FisheyeChannel[4];
        private readonly UnityEngine.Events.UnityAction[] toggles = new UnityEngine.Events.UnityAction[4];
        private readonly G2FisheyeChannel.ReaderState[] seen = new G2FisheyeChannel.ReaderState[4];
        private int rgbIndex = 0;
        private float restartAt;
        private bool pending;
        private double lastRgbStamp;

        public void ShowFisheyes() => Select(Fisheye);
        public void NextResolution() => ChangeSize(1);
        public void PreviousResolution() => ChangeSize(-1);

        private readonly bool[] active=new bool[8];
        private static readonly G2Feature[] ViewFeatures = { G2Feature.Rgb, G2Feature.TofDepth,
            G2Feature.TofInfrared, G2Feature.MrCapture, G2Feature.Fisheye, G2Feature.Rgbd, G2Feature.PointCloud };
        private G2SceneSettings settings;
        private G2RtspStream rtsp;
        private G2RtspSource previousRtspSource;
        private Button rtspButton;
        private TMP_Text rtspLabel;
        private int streamingView = -1;
        private string notification;
        private float nextRtspStatus;
        private bool ViewAllowed(int view) => !settings || (view == Imu ? settings.imu : settings.Allows(ViewFeatures[view]));
        private bool CanStream => !settings || settings.rtsp;
        private readonly RawImage[] views=new RawImage[8];
        private readonly RectTransform[] cards=new RectTransform[8];
        private readonly TMP_Text[] labels=new TMP_Text[8];
        private readonly Button[] switches=new Button[8];
        private readonly float[] fresh=new float[8];
        private readonly int[] counts=new int[8];
        private readonly bool[] owned=new bool[3];
        private TMP_Text vectors;
        private int cursor, recording=-1;
        private float statsAt, cloudPoll;
        private bool runningCloud,runningRgbd,watching;
        private GameObject hit;
        private Mesh hitMesh;
        private XvRgbdManager mapper;
        private XvCameraManager cloudOwner;
        private TofStreamMode previousTof;
        private SonyTofLibMode previousSony;
        private readonly Vector2[] samples=new Vector2[32*18];
        private readonly Vector3[] sampled=new Vector3[32*18];
        private API.pointer_3dpose[] results=new API.pointer_3dpose[32*18];
        private bool NeedsCloudMap => active[Cloud] && (active[1] || active[2] || active[Rgbd]);
        private bool NeedsRgbd => active[Rgbd] || NeedsCloudMap;
        private bool NeedsRgb => active[0] || active[Mixed] || NeedsRgbd;
        private bool Spatial => active[Cloud] || active[Rgbd] || active[Mixed];
        private int Source => active[Mixed] ? Mixed : active[0] ? 0 : active[Rgbd] ? Rgbd : -1;

        private void MakeCards()
        {
            var area=preview.transform.parent;
            for(int i=0;i<8;i++)
            {
                if(i<5)switches[i]=buttons[i];
                var card=(RectTransform)new GameObject(Names[i],typeof(RectTransform)).transform;
                cards[i]=card;
                card.SetParent(area,false);
                card.gameObject.layer=5;
                card.sizeDelta=new Vector2(720,450);
                var bg=card.gameObject.AddComponent<Image>();
                bg.raycastTarget=false;
                bg.color=new Color(0.045f,0.1f,0.15f,1);
                labels[i]=Instantiate(hint,card,false);
                labels[i].rectTransform.anchoredPosition=new Vector2(0,201);
                labels[i].fontSize=31;
                labels[i].color=new Color(0.42f,0.94f,0.87f);
                if(i==Fisheye)grid.transform.SetParent(card,false);
                else if(i==Imu)
                {
                    vectors=Instantiate(hint,card,false);
                    vectors.fontSize=32;
                }
                else
                {
                    var img=i==Rgbd ? preview : Instantiate(preview,card,false);
                    views[i]=img;
                    img.transform.SetParent(card,false);
                    img.rectTransform.anchoredPosition=new Vector2(0,-22);
                    img.uvRect=i==0 || i==Rgbd ? new Rect(1,1,-1,-1) :
                        i==1 || i==2 ? new Rect(0,1,1,-1) : new Rect(0,0,1,1);
                    img.raycastTarget=i==Rgbd;
                    img.enabled=false;
                }
                card.gameObject.SetActive(false);
            }
            grid.GetComponent<RectTransform>().anchoredPosition=new Vector2(0,-22);
            marker.transform.SetParent(cards[Rgbd],false);
            marker.transform.SetAsLastSibling();
            marker.fontSize=52;
            buttons[5].GetComponentInChildren<TMP_Text>(true).text="Stop all";
            legend.gameObject.SetActive(false);

            status.gameObject.SetActive(false);
            title.fontSize=26;
            help.fontSize=21;
            help.rectTransform.anchoredPosition=new Vector2(-6,-248);
            help.rectTransform.sizeDelta=new Vector2(932,48);
        }

        private void Arrange()
        {
            int n=0;
            for(int i=0;i<8;i++)if(active[i])n++;
            int cols=n<=1?1:n<=4?2:3;
            int rows=Math.Max(1,(n+cols-1)/cols);
            float scale=Mathf.Min(714f/cols/720f,400f/rows/450f);
            int k=0;
            for(int i=0;i<8;i++)
            {
                cards[i].gameObject.SetActive(active[i]);
                var palette=switches[i].colors;
                palette.normalColor=palette.selectedColor=active[i]?new Color(0.02f,0.46f,0.41f):new Color(0.14f,0.24f,0.34f);
                palette.highlightedColor=active[i]?new Color(0.07f,0.59f,0.53f):new Color(0.21f,0.36f,0.54f);
                palette.disabledColor = new Color(.10f, .15f, .21f);
                switches[i].colors=palette;
                switches[i].interactable=ViewAllowed(i);
                var controlLabel = switches[i].GetComponentInChildren<TMP_Text>(true);
                controlLabel.color = switches[i].interactable ? Color.white : new Color(.56f, .62f, .68f);
                controlLabel.text=(active[i]?"- ":"+ ")+
                    new[]{"RGB","Depth","ToF IR","MR","Fisheye","RGBD","Cloud","IMU"}[i];
                if(!active[i])continue;
                int row=k/cols, size=Math.Min(cols,n-row*cols);
                cards[i].anchoredPosition=new Vector2((k%cols-(size-1)*0.5f)*(720*scale+5),((rows-1)*0.5f-row)*(450*scale+5));
                cards[i].localScale=Vector3.one*scale;
                labels[i].fontSize=n>4 ? 39 : 30;
                k++;
            }
            title.text=n==0?"Overview":n+" active";
            info.text=Source<0 ? "" : Source==Mixed?"Capture: MR":"Capture: RGB";
            hint.text="";
            nextRtspStatus=0;
            help.gameObject.SetActive(!active[0]);
            help.alignment = TextAlignmentOptions.Center;
            help.text=n==0 ? "Select multiple views to compare them. Stop all releases the sensors." :
                NeedsCloudMap ? "Cloud uses RGB and depth." : active[Rgbd] ? "Pinch the RGBD image to measure distance." :
                active[Mixed] ? "MR combines the camera image with virtual objects." :
                active[Fisheye] ? "Select a tile to stop or retry its camera." :
                active[Cloud] ? "Look around to see points in the room. Expand restores the panel." :
                active[1] ? "Depth shows distance. ToF IR shows reflected infrared light." :
                "Pinch - to close a view.";
            resolutionControls.SetActive(active[0]);
            requestedSize.text=Labels[rgbIndex];
            layout.gameObject.SetActive(Spatial && !showingTips);
            if(!Spatial)SetPanel(false);
            RefreshActions();
        }

        private void Present(int i,Texture tex,int w,int h)
        {
            if(!active[i] || !tex || w<=0 || h<=0)return;
            var img=views[i];
            if(!img.enabled || img.texture!=tex)
            {
                img.rectTransform.sizeDelta=new Vector2(w,h)*Mathf.Min(712f/w,395f/h);
                labels[i].text=Names[i]+"   "+w+" x "+h;
            }
            img.texture=tex;
            img.enabled=true;
            fresh[i]=Time.unscaledTime;
            counts[i]++;
            if (i == streamingView && rtsp && rtsp.IsRunning)
                rtsp.SetFrame(tex, img.uvRect);
            if(recording==i)newFrame=true;
        }

        private void ClearView(int i)
        {
            if (streamingView == i) StopRtsp();
            if(views[i]){views[i].texture=null;views[i].enabled=false;}
            if(i==Imu)vectors.text="";
            if(i==Cloud)HidePoints();
            if(i==Rgbd){marker.enabled=false;if(hit)hit.SetActive(false);}
            if(i==Mixed)referenceCube.gameObject.SetActive(false);
            counts[i]=0;
            labels[i].text=Names[i]+"   /   Waiting";
        }

        private void ChangeSize(int step)
        {
            if(!active[0] || paused || capture.Recording)return;
            if(runningRgbd || active[Mixed] || (!pending && !owned[0]))
            {Note("Close MR and RGBD users before changing RGB size");return;}
            if(!pending){ClearView(0);Direct(0,false);}
            rgbIndex=(rgbIndex+Sizes.Length+step)%Sizes.Length;
            requestedSize.text=Labels[rgbIndex];
            pending=true;
            restartAt=Time.unscaledTime+0.5f;
        }

        private void Direct(int index,bool wanted)
        {
            if(owned[index]==wanted)return;
            if(wanted)api.StartSensor(Streams[index]);
            else api.StopSensor(Streams[index]);
            owned[index]=wanted;
        }

        private void NativeCloud(bool wanted)
        {
            if(wanted==runningCloud)return;
            if(wanted)
            {
                cloudOwner=FindObjectOfType<XvCameraManager>();
                if(cloudOwner)
                {
                    previousTof=cloudOwner.XvTofCameraParameter.tofStreamMode;
                    previousSony=cloudOwner.XvTofCameraParameter.sonyTofLibMode;
                }
                api.StartTofPointCloud();
                if(!cloudOwner)
                {
                    cloudOwner=FindObjectOfType<XvCameraManager>();
                    previousTof=TofStreamMode.DepthOnly;
                    previousSony=SonyTofLibMode.IQMIX_SF;
                }
                runningCloud=true;
            }
            else
            {
                api.StopTofPointCloud();
                runningCloud=false;
                if(api.IsSimulation && !owned[1])api.StopSensor(Streams[1]);
                if(cloudOwner)
                {
                    cloudOwner.XvTofCameraParameter.tofStreamMode=previousTof;
                    cloudOwner.XvTofCameraParameter.sonyTofLibMode=previousSony;
                }
            }
        }

        private void SyncFrames()
        {
            bool wanted=api && !paused && (NeedsRgb || active[1] || active[2]);
            if(watching==wanted)return;
            if(wanted)api.CameraFrameArrived+=OnFrame;
            else if(api)api.CameraFrameArrived-=OnFrame;
            watching=wanted;
        }
        private void Reconcile()
        {
            SyncFrames();
            if(!NeedsRgb){width=height=0;lastRgbStamp=0;rgbTime=float.NegativeInfinity;}
            if(!api)return;
            bool native=active[Cloud] && !NeedsCloudMap;
            if(!native)NativeCloud(false);
            if(NeedsRgb && !pending && !owned[0] && !runningRgbd && !composite.IsOn)
            {
                lastRgbStamp=0;
                api.ConfigureRgb(new SingrayG2RgbSettings{resolution=Sizes[rgbIndex]});
            }
            // Keep independent direct readers alive while RGBD changes its own leases.
            Direct(0,active[0] && !pending);
            Direct(1,active[1]);
            Direct(2,active[2]);
            if(NeedsRgbd!=runningRgbd)
            {
                if(NeedsRgbd)
                {
                    api.StartRgbd();
                    mapper=FindObjectOfType<XvRgbdManager>();
                }
                else
                {
                    api.StopRgbd();
                    mapper=null;
                    if(api.IsSimulation)
                        for(int i=0;i<2;i++)if(owned[i] && !api.IsSensorRunning(Streams[i]))api.StartSensor(Streams[i]);
                }
                runningRgbd=NeedsRgbd;
            }
            if(api.IsSimulation && runningRgbd)
                for(int i=0;i<2;i++)if(!api.IsSensorRunning(Streams[i]))api.StartSensor(Streams[i]);
            if(native)NativeCloud(true);
            if(active[Cloud])labels[Cloud].text=NeedsCloudMap?"RGBD samples":"ToF cloud";
        }




        private void OpenGrid()
        {
            grid.SetActive(true);
            hint.text = "";
            help.text = "Pinch a tile to stop or retry";
            for (int i=0; i<4; i++)
            {
                readers[i] = new G2FisheyeChannel(i);
                readers[i].Start();
                ShowTile(i);
            }
        }

        private void ToggleTile(int i)
        {
            if (!active[Fisheye] || !ViewAllowed(Fisheye) || paused) return;
            if (readers[i].IsOpen) readers[i].Stop();
            else readers[i].Start();
            ShowTile(i);
        }

        private void ShowTile(int i)
        {
            var reader = readers[i];
            seen[i] = reader.State;
            var texture = reader.Texture;
            feeds[i].texture = texture;
            feeds[i].enabled = texture != null;
            if (texture)
            {
                feeds[i].rectTransform.sizeDelta = new Vector2(texture.width,texture.height) *
                    Mathf.Min(346f/texture.width,155f/texture.height);
                captions[i].text = $"CAM {i}    {texture.width} x {texture.height}";
            }
            else captions[i].text = $"CAM {i}    {reader.State}";
        }

        private void PollGrid()
        {
            int live=0, open=0;
            for(int i=0;i<4;i++)
            {
                var reader = readers[i];
                if (reader.Poll())
                {
                    var owner = G2SdkManager.Active;
                    if (owner && owner.gameObject.scene == gameObject.scene) owner.Diagnostics.RecordFisheye(reader);
                }
                if (reader.State != seen[i] || !ReferenceEquals(reader.Texture, feeds[i].texture)) ShowTile(i);
                if (reader.State == G2FisheyeChannel.ReaderState.Live) live++;
                if (reader.IsOpen) open++;
            }
            string countText = live switch { 4=>"4 / 4", 3=>"3 / 4", 2=>"2 / 4", 1=>"1 / 4", _=>"0 / 4" };
            labels[Fisheye].text="Fisheye   "+countText;
        }

        private void CloseGrid()
        {
            for(int i=0;i<4;i++)
            {
                if (feeds[i]) { feeds[i].texture = null; feeds[i].enabled = false; }
                try { readers[i]?.Dispose(); } catch(Exception error){Debug.LogException(error);}
                readers[i]=null;
            }
            if (grid) grid.SetActive(false);
        }


        private const int Mixed = 3;
        private ulong rendered, displayed;
        private static readonly SingrayG2SensorStream[] Streams =
        {
            SingrayG2SensorStream.Rgb, SingrayG2SensorStream.TofDepth, SingrayG2SensorStream.TofInfrared
        };
        private static readonly string[] Names = { "RGB camera", "ToF depth", "ToF infrared", "Mixed reality", "Fisheye cameras", "RGBD", "Point cloud", "IMU" };
        private SingrayG2Manager api;

        private bool paused;
        private int width, height;

        private const int Rgbd=5, Cloud=6, Imu=7;
        private readonly G2PreviewCapture capture = new G2PreviewCapture();
        private Button photo, record;
        private TMP_Text recordLabel, marker, notice;
        private Texture2D cloudMap;
        private Color32[] dots;
        private float nextPoll, clearAt;
        private bool newFrame;
        private double imuStamp;

        // The SDK returns left-handed SLAM coordinates. Apply the XR tracking origin once.
        private Transform trackingSpace;
        private Camera eye;
        private GameObject spatial;
        private Mesh pointMesh;
        private readonly System.Collections.Generic.List<Vector3> vertices = new System.Collections.Generic.List<Vector3>(60000);
        private readonly System.Collections.Generic.List<int> faces = new System.Collections.Generic.List<int>(240000);
        private static readonly int[] Octahedron = {0,2,4, 2,1,4, 1,3,4, 3,0,4, 2,0,5, 1,2,5, 3,1,5, 0,3,5};
        private Button af, mf, layout;
        private Vector2 selected = Vector2.one*0.5f;
        private bool compact;
        private float nextLens;
        private Vector3 fullPosition;

        private void SetupSpatial()
        {
            eye=GetComponent<Canvas>().worldCamera;
            trackingSpace=eye.transform.parent;
            fullPosition=transform.localPosition;
            // Use the same virtual geometry in both views. The camera canvas stays off the headset.
            foreach(var t in referenceCube.GetComponentsInChildren<Transform>(true)) t.gameObject.layer=0;
            var background=composite.GetComponentInChildren<RawImage>(true);
            background.material=null;
            background.uvRect=new Rect(1,1,-1,-1);
            composite.BgCamera.cullingMask=(eye.cullingMask & ~(1<<5)) | (1<<background.gameObject.layer);
            composite.transform.SetParent(trackingSpace,false);
            var trigger=preview.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();
            var click=new UnityEngine.EventSystems.EventTrigger.Entry {eventID=UnityEngine.EventSystems.EventTriggerType.PointerClick};
            click.callback.AddListener(data=>
            {
                if(!active[Rgbd] || !(data is UnityEngine.EventSystems.PointerEventData e))return;
                var rt=preview.rectTransform;
                var hit=e.pointerCurrentRaycast;
                if (!hit.isValid) return;
                var local=rt.InverseTransformPoint(hit.worldPosition);
                if(rt.rect.Contains(local)) SelectRgbPoint(Rect.PointToNormalized(rt.rect,local));
            });
            trigger.triggers.Add(click);
        }

        public void SelectRgbPoint(Vector2 normalized)
        {
            if(!active[Rgbd] || !preview.enabled || !Finite(normalized))return;
            selected=new Vector2(Mathf.Clamp01(normalized.x),Mathf.Clamp01(normalized.y));
            nextPoll=0;
            if(hit)hit.SetActive(false);
        }

        private void SetPanel(bool small)
        {
            compact=small;
            // Reserve space for the navigation row above RGBD, cloud and capture controls.
            transform.localScale=Vector3.one*(small ? 0.00044f : InHub ? 0.000704f : 0.00077f);
            transform.localPosition=fullPosition + Vector3.down * (small ? .177f : InHub ? .024f : 0f);
            if(layout)layout.GetComponentInChildren<TMP_Text>(true).text=small ? "Expand" : "Lower";
        }

        private void SetLens(bool auto)
        {
            if(!active[0] || !views[0].enabled || capture.Recording || pending || Time.unscaledTime<nextLens)return;
            nextLens=Time.unscaledTime+0.7f;
            string label=auto ? "AF / Zoom" : "MF / Prime";
#if UNITY_ANDROID && !UNITY_EDITOR
            if(!api || api.IsSimulation || !API.xslam_ready()){ Note("Lens unavailable"); return; }
            try
            {
                bool accepted=auto ? API.xslam_zoom_lens() : API.xslam_prime_lens();
                Note(label+(accepted ? " requested" : " rejected"));
            }
            catch(Exception e){ Debug.LogException(e); Note("Lens request failed"); }
#else
            Note(label+" requires G2");
#endif
        }

        private void BeginPoints(bool cloud)
        {
            var spatial=new GameObject(cloud ? "ToF world points" : "RGBD hit");
            spatial.SetActive(false);
            spatial.transform.SetParent(trackingSpace,false);
            var pointMesh=new Mesh {name="Measured samples"};
            if(cloud){this.spatial=spatial;this.pointMesh=pointMesh;}
            else {hit=spatial;hitMesh=pointMesh;}
            pointMesh.MarkDynamic();
            spatial.AddComponent<MeshFilter>().sharedMesh=pointMesh;
            var renderer=spatial.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=referenceCube.GetComponentsInChildren<MeshRenderer>(true)[cloud ? 0 : 4].sharedMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
        }

        private void Dot(Vector3 p,float size)
        {
            int start=vertices.Count;
            vertices.Add(p+Vector3.right*size); vertices.Add(p-Vector3.right*size);
            vertices.Add(p+Vector3.up*size); vertices.Add(p-Vector3.up*size);
            vertices.Add(p+Vector3.forward*size); vertices.Add(p-Vector3.forward*size);
            foreach(int i in Octahedron)faces.Add(start+i);
        }

        private void DrawPoints()
        {
            pointMesh.Clear();
            pointMesh.SetVertices(vertices);
            pointMesh.SetTriangles(faces,0,true);
            spatial.SetActive(vertices.Count!=0);
        }
        private void HidePoints()
        {
            if(spatial)spatial.SetActive(false);
        }
        private void DisposePoints()
        {
            HidePoints();
            if(spatial)
            {
                if(Application.isPlaying) Destroy(spatial); else DestroyImmediate(spatial);
            }
            if(pointMesh)
            {
                if(Application.isPlaying) Destroy(pointMesh); else DestroyImmediate(pointMesh);
            }
            pointMesh=null; spatial=null;
            vertices.Clear(); faces.Clear();
        }

        private void PollHit()
        {
            bool fresh=preview.enabled && preview.texture && Time.unscaledTime-this.fresh[Rgbd]<0.5f;
            marker.enabled=fresh;
            if(!fresh){hit.SetActive(false);labels[Rgbd].text="Waiting for RGB";return;}
            var r=preview.rectTransform;
            marker.rectTransform.anchoredPosition=r.anchoredPosition+Vector2.Scale(selected-Vector2.one*0.5f,r.rect.size);
            var uv=preview.uvRect;
            var pixel=new Vector2(Mathf.Clamp(Mathf.Floor((uv.x+uv.width*selected.x)*width),0,width-1),
                Mathf.Clamp(Mathf.Floor((1-uv.y-uv.height*selected.y)*height),0,height-1));
            if(!api.TryGetRgbPixelWorldPosition(pixel,out var p) || !Finite(p))
            {
                hit.SetActive(false);labels[Rgbd].text="No depth here. Pinch another pixel.";return;
            }
            var world=trackingSpace ? trackingSpace.TransformPoint(p) : p;
            float distance=Vector3.Distance(world,eye.transform.position);
            if(distance<0.03f){hit.SetActive(false);labels[Rgbd].text="No valid depth";return;}
            vertices.Clear(); faces.Clear();
            Dot(p,Mathf.Clamp(distance*0.006f,0.005f,0.025f));
            hitMesh.Clear();hitMesh.SetVertices(vertices);hitMesh.SetTriangles(faces,0,true);hit.SetActive(true);
            labels[Rgbd].text=$"RGBD   {pixel.x:0}, {pixel.y:0}   {distance:F2} m";
        }

        private void PlotCloud(Vector3[] points)
        {
            Array.Clear(dots,0,dots.Length);
            vertices.Clear();faces.Clear();
            int stride=Math.Max(1,(points.Length+9999)/10000);
            Vector3 head=eye.transform.localPosition;
            var yaw=Quaternion.Inverse(Quaternion.Euler(0,eye.transform.localEulerAngles.y,0));
            for(int i=0;i<points.Length;i+=stride)
            {
                var p=points[i];
                if(!Finite(p) || p.sqrMagnitude<1e-10f)continue;
                Vector3 relative=p-head;
                float distance=relative.magnitude;
                if(distance<0.08f || distance>12f)continue;
                Dot(p,Mathf.Clamp(distance*0.0028f,0.002f,0.012f));
                var local=yaw*relative;
                if(local.z<0 || local.z>=4 || Mathf.Abs(local.x)>=3)continue;
                int x=Mathf.Clamp((int)(180+local.x*60),0,359);
                int y=Mathf.Clamp((int)(local.z*50),0,199);
                dots[x+y*360]=Color.Lerp(Color.cyan,Color.yellow,Mathf.Clamp01(local.y+0.5f));
            }
            DrawPoints();
            cloudMap.SetPixels32(dots);
            cloudMap.Apply(false,false);
            if(vertices.Count==0){ClearView(Cloud);return;}
            Present(Cloud,cloudMap,360,200);
            labels[Cloud].text=(NeedsCloudMap?"RGBD samples   ":"ToF cloud   ")+(vertices.Count/6)+" points";
        }


        private void AddTools()
        {
            if (photo) return;
            var root=(RectTransform)transform;
            Button Tool(string label,int column,UnityEngine.Events.UnityAction action)
            {
                var button=Instantiate(buttons[0],root,false);
                button.name=label;
                button.onClick=new Button.ButtonClickedEvent();
                button.onClick.AddListener(action);
                var rect=(RectTransform)button.transform;
                rect.anchoredPosition=new Vector2(-392+column*196,314);
                rect.sizeDelta=new Vector2(188,54);
                var text=button.GetComponentInChildren<TMP_Text>(true);
                text.text=label;
                text.fontSize=27;
                return button;
            }
            switches[Rgbd]=Tool("RGBD",0,ShowRgbd);
            switches[Cloud]=Tool("Point cloud",1,ShowCloud);
            switches[Imu]=Tool("IMU",2,ShowImu);
            photo=Tool("Photo",3,TakePhoto);
            record=Tool("Record",4,ToggleRecording);
            recordLabel=record.GetComponentInChildren<TMP_Text>(true);
            marker=Instantiate(hint,preview.transform.parent,false);
            marker.text="+";
            marker.color=Color.cyan;
            marker.enabled=false;
            root.localScale=Vector3.one*0.00077f;
            MakeCards();
            SetupSpatial();
            af=Tool("AF / Zoom",0,()=>SetLens(true));
            mf=Tool("MF / Prime",4,()=>SetLens(false));
            layout=Tool("Expand",4,()=>SetPanel(!compact));
            void Place(Button control,float x,float y,float w)
            {
                var rect=(RectTransform)control.transform;
                rect.anchoredPosition=new Vector2(x,y);
                rect.sizeDelta=new Vector2(w,50);
                control.GetComponentInChildren<TMP_Text>(true).fontSize=23;
            }
            Place(af,-397,-247,170); Place(mf,397,-247,170);
            Place(previousSize,-233,0,143); Place(nextSize,233,0,143);
            Place(layout,385,230,185);
            rtspButton=Tool("RTSP",0,ToggleRtsp);
            Place(rtspButton,-398,-310,174);
            tipsButton = Tool("Stream Tips", 0, ToggleTips);
            Place(tipsButton,398,-310,174);
            tipsLabel = tipsButton.GetComponentInChildren<TMP_Text>(true);
            BuildGuide();
            rtspLabel=rtspButton.GetComponentInChildren<TMP_Text>(true);
            requestedSize.fontSize=24;
            RefreshActions();
        }

        private bool HasFrame(int view) => active[view] && views[view].enabled && views[view].texture &&
            Time.unscaledTime - fresh[view] < 1.5f && ViewAllowed(view);

        public void ToggleRtsp()
        {
            if (streamingView >= 0) { StopRtsp(); return; }
            if (!isActiveAndEnabled || paused || !CanStream || !rtspButton) return;
            int view = HasFrame(Mixed) ? Mixed : HasFrame(0) ? 0 : -1;
            if (view < 0) { Note("Open RGB or MR and wait for a frame."); return; }
            rtsp = keys.GetComponent<G2RtspStream>();
            if (!rtsp) rtsp = keys.gameObject.AddComponent<G2RtspStream>();
            if (!rtsp.isActiveAndEnabled || rtsp.IsRunning) { Note("RTSP service is disabled or already in use."); return; }
            previousRtspSource = rtsp.source;
            rtsp.source = G2RtspSource.External;
            if (!rtsp.StartStreaming())
            {
                rtsp.source = previousRtspSource;
                Note("RTSP: " + rtsp.Status);
                return;
            }
            streamingView = view;
            lastReceivers = -1;
            sawVideo = false;
            rtsp.SetFrame(views[view].texture, views[view].uvRect);
            Debug.Log("[G2-VIEW] RTSP " + (view == Mixed ? "MR" : "RGB") + " started");
            clearAt = nextRtspStatus = 0;
            RefreshRtsp();
        }

        private void StopRtsp()
        {
            if (streamingView < 0) return;
            streamingView = -1;
            if (rtsp)
            {
                rtsp.StopStreaming();
                rtsp.source = previousRtspSource;
            }
            Note("RTSP stopped");
        }

        // Keep instructions outside the frame pipeline. The guide never subscribes to a sensor.
        private RectTransform guide;
        private TMP_Text guideTitle, guideIntro, footerTitle, guideFoot, tipsLabel;
        private readonly TMP_Text[] guideRows = new TMP_Text[3];
        private Button tipsButton;
        private bool showingTips, restoreCompact;
        private int lastReceivers = -1;
        private bool sawVideo;
        private static readonly Color Accent = new Color(.33f, .94f, .83f);
        private static readonly Color Muted = new Color(.75f, .83f, .91f);

        private RectTransform Backplate(string name, Transform parent, float x, float y, float w, float h, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = color;
            return rect;
        }

        private TMP_Text CopyLabel(string name, Transform parent, float x, float y, float width,
            float height, float size, Color color, bool centered = false)
        {
            var label = Instantiate(hint, parent, false);
            label.name = name;
            label.gameObject.layer = gameObject.layer;
            label.text = "";
            label.raycastTarget = false;
            label.rectTransform.anchoredPosition = new Vector2(x, y);
            label.rectTransform.sizeDelta = new Vector2(width, height);
            label.alignment = centered ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 17;
            label.fontSizeMax = label.fontSize = size;
            label.color = color;
            label.richText = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        private void BuildGuide()
        {
            var surface = new Color(.044f, .095f, .148f);
            var rule = new Color(.12f, .23f, .31f);
            var strip = Backplate("Stream status", transform, 0, -310, 592, 62, surface);
            footerTitle = CopyLabel("Stream state", strip, 0, 13, 570, 28, 21, Accent, true);
            notice = CopyLabel("Stream detail", strip, 0, -13, 574, 29, 23, Color.white, true);
            guide = Backplate("Camera guide", cards[0].parent, 0, 0, 720, 405, surface);
            guide.GetComponent<Image>().raycastTarget = true;
            guideTitle = CopyLabel("Guide heading", guide, 0, 153, 652, 53, 37, Color.white);
            guideIntro = CopyLabel("Guide intro", guide, 0, 109, 652, 40, 23, Accent);
            Backplate("Divider", guide, 0, 75, 650, 2, rule);
            for (int i = 0; i < guideRows.Length; ++i)
            {
                float y = 31 - i * 66;
                var badge = Backplate("Step " + (i + 1), guide, -301, y, 48, 46, new Color(.043f,.227f,.244f));
                CopyLabel("Number", badge, 0, 0, 45, 42, 24, Accent, true).text = (i + 1).ToString();
                guideRows[i] = CopyLabel("Instruction " + (i + 1), guide, 34, y, 574, 52, 25, Color.white);
            }
            guideFoot = CopyLabel("Guide note", guide, 0, -165, 654, 43, 21, Muted);
            hint.text = "";
        }

        private bool HasStreamSource => ViewAllowed(0) || ViewAllowed(Mixed);
        private string SourceChoices => ViewAllowed(0) && ViewAllowed(Mixed) ? "RGB or MR" : ViewAllowed(0) ? "RGB" : "MR";
        private int ReadySource => HasFrame(Mixed) ? Mixed : HasFrame(0) ? 0 : -1;

        private void ToggleTips()
        {
            if (!isActiveAndEnabled || paused) return;
            showingTips = !showingTips;
            if (showingTips)
            {
                restoreCompact = compact;
                if (compact) SetPanel(false);
            }
            else
            {
                if (restoreCompact && Spatial) SetPanel(true);
                restoreCompact = false;
            }
            nextRtspStatus = 0;
            RefreshRtsp();
        }

        private void UpdateGuide(bool running, int ready)
        {
            bool empty = Array.IndexOf(active, true) < 0;
            bool offerStream = CanStream && HasStreamSource;
            tipsLabel.text = showingTips ? "Close tips" : offerStream ? "Stream Tips" : "View tips";
            layout.gameObject.SetActive(Spatial && !showingTips);
            guide.gameObject.SetActive(showingTips || empty);
            if (!guide.gameObject.activeSelf) return;
            if (showingTips && offerStream)
            {
                guideTitle.text = "Stream to a computer";
                guideIntro.text = "Use a trusted LAN. Anyone on it can view this stream.";
                guideRows[0].text = running ? (streamingView == Mixed ? "MR" : "RGB") + " selected. Keep this page open."
                    : ready >= 0 ? "Press Start RTSP below the preview." : "Open " + SourceChoices + ", then press Start RTSP.";
                guideRows[1].text = "In VLC, enable RTSP over TCP.";
                guideRows[2].text = "Press Ctrl+N and use the URL shown below.";
                guideFoot.text = running ? "Stop RTSP before switching sources or leaving Camera."
                    : "The stream URL appears after you start RTSP.";
                return;
            }
            guideTitle.text = offerStream ? "Preview and stream" : "Camera viewer";
            guideIntro.text = "Pinch + to open a view or - to close it.";
            guideRows[0].text = offerStream ? "Select " + SourceChoices + " to preview video." : "Select a camera or sensor to get started.";
            guideRows[1].text = offerStream ? "Wait for video, then press Start RTSP." : "Combine views to compare sensor data.";
            guideRows[2].text = offerStream ? "Open Stream Tips for VLC setup." : "Use Stop all to release the sensors.";
            guideFoot.text = offerStream && ViewAllowed(Mixed) && ViewAllowed(0)
                ? "With both views ready, the stream starts from MR." : "A dimmed control is not available in the current mode.";
        }

        private void RefreshRtsp()
        {
            if (!rtspButton) return;
            if (streamingView >= 0 && (!CanStream || !rtsp || !rtsp.IsRunning))
            {
                string error = rtsp && !rtsp.IsRunning ? rtsp.Status : null;
                StopRtsp();
                if (!string.IsNullOrEmpty(error) && error != "Stopped") Note("RTSP: " + error);
            }
            bool running = streamingView >= 0;
            int ready = ReadySource;
            bool available = CanStream && HasStreamSource;
            bool canPress = available && (running || ready >= 0);
            if (Time.unscaledTime < nextRtspStatus && rtspButton.interactable == canPress) return;
            nextRtspStatus = Time.unscaledTime + .25f;
            rtspButton.interactable = canPress;
            rtspLabel.text = running ? "Stop RTSP" : "Start RTSP";
            rtspLabel.color = canPress ? Color.white : new Color(.61f,.67f,.73f);
            var palette = rtspButton.colors;
            palette.normalColor = palette.selectedColor = running ? new Color(.50f,.16f,.195f) : new Color(.03f,.4f,.365f);
            palette.highlightedColor = running ? new Color(.64f,.22f,.26f) : new Color(.05f,.54f,.48f);
            palette.disabledColor = new Color(.15f,.22f,.29f);
            rtspButton.colors = palette;
            UpdateGuide(running, ready);
            bool hasNotice = Time.unscaledTime < clearAt && !string.IsNullOrEmpty(notification);
            footerTitle.color = Accent;
            if (running)
            {
                string source = streamingView == Mixed ? "MR" : "RGB";
                int clients = rtsp.ReceiverCount;
                long frames = rtsp.SentFrames;
                if (clients != lastReceivers || (!sawVideo && frames > 0))
                {
                    Debug.Log($"[G2-VIEW] RTSP {source} receivers={clients} frames={frames}");
                    lastReceivers = clients;
                    sawVideo |= frames > 0;
                }
                string waiting = rtsp.BoundPort == rtsp.port ? "Waiting for player" :
                    rtsp.port + " busy / Using " + rtsp.BoundPort;
                if (rtsp.Url.Contains("<device-ip>")) waiting = "Replace <G2-IP> with the device IP";
                footerTitle.text = hasNotice ? notification : source + "   /   " +
                    (clients == 0 ? waiting : frames == 0 ? "Player connected" :
                    clients + (clients == 1 ? " player" : " players") + "   /   " + frames + (frames == 1 ? " frame sent" : " frames sent"));
                notice.text = rtsp.Url.Replace("<device-ip>", "<G2-IP>");
                return;
            }
            if (!available)
            {
                footerTitle.color = Muted;
                footerTitle.text = "Streaming off";
                notice.text = hasNotice ? notification : "Enable RTSP and a video source in G2 Settings.";
                return;
            }
            footerTitle.text = ready >= 0 ? (ready == Mixed ? "MR" : "RGB") + " ready" :
                active[0] || active[Mixed] ? "Waiting for video" : "RTSP video";
            notice.text = hasNotice ? notification : ready >= 0 ? "Start RTSP to show the player URL." :
                "Open " + SourceChoices + " to enable streaming.";
        }

        private void RefreshActions()
        {
            bool lens=active[0];
            af.gameObject.SetActive(lens);
            mf.gameObject.SetActive(lens);
            af.interactable=mf.interactable=lens && views[0].enabled && !capture.Recording && Time.unscaledTime>=nextLens;
            layout.gameObject.SetActive(Spatial && !showingTips);
            int src=Source;
            bool live=src>=0 && views[src].enabled && views[src].texture;
            nextSize.interactable=previousSize.interactable=!capture.Recording && !runningRgbd && !active[Mixed];
            photo.interactable=live && !capture.Recording;
            record.interactable=live || capture.Recording;
            if(capture.Recording)info.text=recording==Mixed?"Recording MR":"Recording RGB";
            else if(recording<0)info.text=Source<0?"":Source==Mixed?"Capture: MR":"Capture: RGB";
            recordLabel.text=capture.Recording ? "End  "+capture.Frames : "Record";
            RefreshRtsp();
        }
        private void Note(string value)
        {
            notification=value;
            nextRtspStatus=0;
            if (notice && streamingView < 0) notice.text=value;
            clearAt=Time.unscaledTime+5;
            Debug.Log("[G2-VIEW] "+value);
        }
        private void Saved(string path)
        {
            if (!string.IsNullOrEmpty(path)) Note("Saved   G2Captures/"+System.IO.Path.GetFileName(path));
        }
        public void TakePhoto()
        {
            if (!photo.interactable || Source<0 || !views[Source].texture) return;
            capture.Rotate180=Source!=Mixed;
            try { Saved(capture.Photo(views[Source].texture)); }
            catch (Exception e) { Debug.LogException(e); Note("Photo failed. Check storage."); }
        }
        public void ToggleRecording()
        {
            if (capture.Recording) { FinishVideo(); return; }
            if (!record.interactable || Source<0 || !views[Source].texture) return;
            try
            {
                capture.Rotate180=Source!=Mixed;
                recording=Source;
                capture.Begin(views[recording].texture);
                info.text=recording==Mixed?"Recording MR":"Recording RGB";
                Note("Recording   /   30 seconds maximum   /   No audio");
            }
            catch (Exception e) { Debug.LogException(e); Note("Recording failed. Check storage."); }
            RefreshActions();
        }
        private void FinishVideo()
        {
            try { Saved(capture.End()); }
            catch (Exception e) { Debug.LogException(e); Note("Cannot finalize recording."); }
            recording=-1;newFrame=false;
            if (record) RefreshActions();
        }
        private void TickCapture()
        {
            if (capture.Recording && newFrame)
            {
                try
                {
                    capture.Push(views[recording].texture);
                    if (!capture.Recording) {Saved(capture.LastFile);recording=-1;}
                }
                catch (Exception e) { Debug.LogException(e); Note("Recording interrupted."); }
            }
            newFrame=false;
            RefreshActions();
        }
        public void ShowRgbd() => Select(Rgbd);
        public void ShowCloud() => Select(Cloud);
        public void ShowImu() => Select(Imu);

        private static bool Finite(Vector3 v) => !float.IsInfinity(v.sqrMagnitude) && !float.IsNaN(v.sqrMagnitude);
        private void OnEnable()
        {
            settings = keys.GetComponent<G2SceneSettings>();
            if (settings) rgbIndex = Mathf.Clamp((int)settings.rgbSize, 0, Sizes.Length - 1);
            AddTools();
            keys.KeyClick += OnClick;
            buttons[0].onClick.AddListener(ShowRgb);
            buttons[1].onClick.AddListener(ShowDepth);
            buttons[2].onClick.AddListener(ShowInfrared);
            buttons[3].onClick.AddListener(ShowMixedReality);
            buttons[4].onClick.AddListener(ShowFisheyes);
            buttons[5].onClick.AddListener(Stop);
            previousSize.onClick.AddListener(PreviousResolution);
            nextSize.onClick.AddListener(NextResolution);
            for(int i=0;i<4;i++)
            {
                int index=i;
                toggles[i] = () => ToggleTile(index);
                tiles[i].onClick.AddListener(toggles[i]);
            }
            Arrange();
        }

        private void OnDisable()
        {
            if (keys) keys.KeyClick -= OnClick;
            if (buttons[0]) buttons[0].onClick.RemoveListener(ShowRgb);
            if (buttons[1]) buttons[1].onClick.RemoveListener(ShowDepth);
            if (buttons[2]) buttons[2].onClick.RemoveListener(ShowInfrared);
            if (buttons[3]) buttons[3].onClick.RemoveListener(ShowMixedReality);
            if (buttons[4]) buttons[4].onClick.RemoveListener(ShowFisheyes);
            if (buttons[5]) buttons[5].onClick.RemoveListener(Stop);
            if (previousSize) previousSize.onClick.RemoveListener(PreviousResolution);
            if (nextSize) nextSize.onClick.RemoveListener(NextResolution);
            for(int i=0;i<4;i++) if(tiles[i]) tiles[i].onClick.RemoveListener(toggles[i]);
            Stop();
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused && photo) Stop();
        }

        private void OnClick(SingrayKeyEvent key)
        {
            if (paused || !isActiveAndEnabled || key.Key != SingrayKeyCode.Confirm ||
                (settings && !settings.Allows(G2Feature.KeyInput))) return;
            for (int step = 0; step < active.Length; ++step)
            {
                int view = cursor;
                cursor = (cursor + 1) % active.Length;
                if (!ViewAllowed(view)) continue;
                Select(view);
                return;
            }
        }

        public void ShowMixedReality() => Select(Mixed);
        public void ShowRgb() => Select(0);
        public void ShowDepth() => Select(1);
        public void ShowInfrared() => Select(2);
        // Keep the example fixed in tracking space until the user reopens MR.
        private void LateUpdate()
        {
            if (!active[Mixed] || !composite.HasFrame || referenceCube.gameObject.activeSelf || (rendered==displayed && Time.unscaledTime-fresh[Mixed]>1.5f)) return;
            var cameraPose = composite.BgCamera.transform;
            referenceCube.SetPositionAndRotation(cameraPose.TransformPoint(0,0,1.25f),
                cameraPose.rotation * Quaternion.Euler(-18,30,0));
            referenceCube.gameObject.SetActive(true);
        }

        private void OnCameraRendered(ScriptableRenderContext context, Camera camera)
        {
            if (active[Mixed] && camera == composite.BgCamera && composite.HasFrame)
                rendered = composite.FrameSequence;
        }

        public void Stop()
        {
            showingTips = restoreCompact = false;
            StopRtsp();
            clearAt = 0;
            pending=false;
            FinishVideo();
            // Stop every owned stream even when an unrelated native release throws.
            void Attempt(Action stop)
            {
                try { stop(); }
                catch(Exception error){Debug.LogException(error);}
            }
            Attempt(()=>ReleaseOne(Mixed));
            for(int i=7;i>=0;i--)if(active[i])Attempt(()=>ReleaseOne(i));
            SyncFrames();
            width=height=0;lastRgbStamp=0;rgbTime=float.NegativeInfinity;
            if(api)
            {
                Attempt(()=>NativeCloud(false));
                for(int i=0;i<3;i++)if(owned[i])Attempt(()=>Direct(i,false));
                if(runningRgbd)Attempt(()=>{api.StopRgbd();runningRgbd=false;mapper=null;});
            }
            cursor=0;
            Arrange();
        }

        private void ReleaseOne(int i)
        {
            if(!active[i])return;
            if(recording==i)FinishVideo();
            active[i]=false;
            if(i==0)pending=false;
            ClearView(i);
            if(i==Fisheye)CloseGrid();
            if(i==Mixed)
            {
                RenderPipelineManager.endCameraRendering-=OnCameraRendered;
                composite.ReleaseCapture(this);
            }
            if(i==Imu && api)api.StopImu();
            if(i==Rgbd)
            {
                if(hit){if(Application.isPlaying)Destroy(hit);else DestroyImmediate(hit);}
                if(hitMesh){if(Application.isPlaying)Destroy(hitMesh);else DestroyImmediate(hitMesh);}
                hit=null;hitMesh=null;
            }
            if(i==Cloud)
            {
                DisposePoints();
                if(cloudMap){if(Application.isPlaying)Destroy(cloudMap);else DestroyImmediate(cloudMap);}
                cloudMap=null;dots=null;
            }
        }

        private void Select(int i)
        {
            if(paused || !isActiveAndEnabled)return;
            if(showingTips) ToggleTips();
            if(active[i])
            {
                ReleaseOne(i);
                Reconcile();
                Arrange();
                return;
            }
            if (!ViewAllowed(i)) return;
            api=SingrayG2Manager.Instance;
            if(!api.IsSdkReady){Note("SDK is starting");return;}
            bool addingDepth=i==1 || i==2 || i==Rgbd;
            bool addsMap=(i==Cloud && (active[1] || active[2] || active[Rgbd])) || (addingDepth && active[Cloud]);
            bool addingRgb=i==0 || i==Mixed || i==Rgbd || addsMap;
            if(addingRgb && pending){Note("Wait for RGB restart");return;}
            if(addingRgb && !NeedsRgb && (api.IsSensorRunning(Streams[0]) || XvCaptureLease.HasOwners(XvCameraStreamType.ARCameraStream)))
            {Note("RGB is in use outside this viewer");return;}
            if((addingDepth || i==Cloud) && !active[1] && !active[2] && !runningRgbd && !runningCloud &&
                (XvCaptureLease.HasOwners(XvCameraStreamType.TofDepthCameraStream) || XvCaptureLease.HasOwners(XvCameraStreamType.TofIRCameraStream)))
            {Note("ToF is in use outside this viewer");return;}
            bool lower=!Spatial;
            active[i]=true;
            fresh[i]=Time.unscaledTime;
            ClearView(i);
            try
            {
                if(i==Rgbd)
                {
                    selected=Vector2.one*0.5f;
                    BeginPoints(false);
                }
                if(i==Cloud)
                {
                    BeginPoints(true);
                    cloudMap=new Texture2D(360,200,TextureFormat.RGBA32,false);
                    dots=new Color32[360*200];
                }
                Reconcile();
                if(NeedsCloudMap && (addingDepth || i==Cloud))Note("Cloud is sampling RGB + depth");
                if(i==Mixed)
                {
                    rendered=displayed=composite.FrameSequence;
                    composite.CaptureType=CaptureType.MR;
                    RenderPipelineManager.endCameraRendering+=OnCameraRendered;
                    composite.AcquireCapture(this);
                }
                if(i==Fisheye)OpenGrid();
                if(i==Imu)
                {
                    imuStamp=double.NegativeInfinity;
                    if(api.StartImu()<0){active[i]=false;SyncFrames();Note("IMU unavailable");}
                }
                if(lower && Spatial)SetPanel(true);
                nextPoll=cloudPoll=0;
                Debug.Log("[G2-VIEW] Enabled "+Names[i]);
            }
            catch(Exception e)
            {
                Debug.LogException(e);
                ReleaseOne(i);
                Reconcile();
                Note(Names[i]+" failed to start");
            }
            Arrange();
        }

        private float rgbTime;
        private void OnFrame(SingrayG2SensorStream stream,SingrayG2CameraFrame frame)
        {
            if(!watching || paused || !isActiveAndEnabled || !frame.Texture || frame.Width<1 || frame.Height<1)return;
            if(stream==Streams[0] && NeedsRgb && !pending)
            {
                if(!api.IsSimulation && (double.IsNaN(frame.Timestamp) || double.IsInfinity(frame.Timestamp) || frame.Timestamp<=lastRgbStamp))return;
                lastRgbStamp=frame.Timestamp;
                rgbTime=Time.unscaledTime;
                width=frame.Width;height=frame.Height;
                Present(0,frame.Texture,width,height);
                Present(Rgbd,frame.Texture,width,height);
            }
            else if(stream==Streams[1])Present(1,frame.Texture,frame.Width,frame.Height);
            else if(stream==Streams[2])Present(2,frame.Texture,frame.Width,frame.Height);
        }

        // Dense SLAM cloud mode cannot own the ToF reader while depth is active.
        private void SampleCloud()
        {
            if(width<32 || height<18 || Time.unscaledTime-rgbTime>0.5f)return;
            for(int i=0;i<samples.Length;i++)
                samples[i]=new Vector2(Mathf.Floor((i%32+0.5f)*width/32),Mathf.Floor((i/32+0.5f)*height/18));
            if(api.IsSimulation)
            {
                for(int i=0;i<samples.Length;i++)
                    if(!api.TryGetRgbPixelWorldPosition(samples[i],out sampled[i]))sampled[i]=Vector3.zero;
            }
            else
            {
                if(!mapper || !mapper.GetRgbPixelPoseList(samples,ref results))return;
                for(int i=0;i<results.Length;i++)sampled[i]=results[i].isValid ? results[i].pointerPose : Vector3.zero;
            }
            PlotCloud(sampled);
        }

        private void Update()
        {
            float now=Time.unscaledTime;
            if(pending && now>=restartAt)
            {
                pending=false;
                fresh[0]=now;
                try{Reconcile();}
                catch(Exception e){Debug.LogException(e);ReleaseOne(0);SyncFrames();Arrange();Note("RGB restart failed");}
            }
            if(active[Fisheye])PollGrid();
            if(active[Mixed] && rendered!=displayed && composite.HasFrame)
            {
                displayed=rendered;
                var tex=composite.BgCamera.targetTexture;
                if(tex && tex.IsCreated())Present(Mixed,tex,tex.width,tex.height);
            }
            if(now>=nextPoll)
            {
                nextPoll=now+0.1f;
                if(active[Rgbd])PollHit();
                if(active[Imu] && api.TryGetImuSample(out var s) && s.Timestamp>imuStamp && !double.IsInfinity(s.Timestamp)
                    && Finite(s.Acceleration) && Finite(s.AngularVelocity) && Finite(s.MagneticField))
                {
                    fresh[Imu]=now;
                    imuStamp=s.Timestamp;
                    labels[Imu].text="IMU    /    X, Y, Z";
                    vectors.text="Acceleration\n"+s.Acceleration.ToString("F2")+"\nGyroscope\n"+s.AngularVelocity.ToString("F2")+"\nMagnetic\n"+s.MagneticField.ToString("F2");
                }
            }
            if(active[Cloud] && now>=cloudPoll)
            {
                cloudPoll=now+(NeedsCloudMap ? 0.25f : 0.1f);
                try
                {
                    if(NeedsCloudMap)SampleCloud();
                    else if(api.TryGetTofPointCloud(out var points) && points!=null)PlotCloud(points);
                }
                catch(Exception e){Debug.LogException(e);Select(Cloud);Note("Cloud unavailable");}
            }
            for(int i=0;i<8;i++)
            {
                if(!active[i] || i==Fisheye || (i==0 && pending))continue;
                float age=now-fresh[i];
                if(age>12){Select(i);Note(Names[i]+" timed out");continue;}
                if(age>(i==Cloud ? 0.65f : 1.5f))
                {
                    if(recording==i)FinishVideo();
                    ClearView(i);
                }
                else if(now-statsAt>=1 && i<=Mixed && views[i].enabled)
                {
                    var tex=views[i].texture;
                    if(tex)labels[i].text=$"{Names[i]}   {tex.width}x{tex.height}   {counts[i]/(now-statsAt):0} fps";
                    counts[i]=0;
                }
            }
            if(now-statsAt>=1)statsAt=now;
            TickCapture();
        }
    }
}
