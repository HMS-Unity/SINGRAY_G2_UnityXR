using System;
using System.Threading.Tasks;
using UnityEngine;
using Singray.Foundation;
using Singray.G2;
using ZXing;
using ZXing.Common;

namespace Singray.Samples
{
    // One copied frame in flight. Only the main thread touches Unity textures and native depth.
    public sealed class G2QrDepth
    {
        public struct Estimate
        {
            public Vector3 Center;
            public Quaternion Rotation;
            public float Width, Residual;
            public int Inliers;
        }
        sealed class Scan
        {
            public string text;
            public float[] pixels;
        }
        public bool Active {get;private set;}
        public string Status {get;private set;}="Auto off";
        public string Text {get;private set;}
        public Estimate Pose {get;private set;}
        public bool Valid {get;private set;}
        SingrayG2Manager api;
        Task<Scan> work;
        byte[] buffer,grayBuffer;
        Scan pending;
        int cursor,hits;
        float next, received, started, lastGood;
        double stamp;
        int generation, ticket;
        bool hasPrevious;
        Estimate previous;
        string previousText;
        readonly Vector3[] samples=new Vector3[25];

        public void Start()
        {
            if(Active)return;
            api=SingrayG2Manager.Instance;
            if(!api.IsSdkReady || api.IsSimulation){Status="G2 unavailable";return;}
            if(XvCaptureLease.HasOwners(XvCameraStreamType.ARCameraStream) ||
               XvCaptureLease.HasOwners(XvCameraStreamType.TofDepthCameraStream))
            { Status="Camera busy. Retry Auto";return; }
            Active=true; received=0; started=Time.realtimeSinceStartup; next=started; stamp=0;
            Status="Starting RGB + depth";
            try
            {
                api.ConfigureRgb(new SingrayG2RgbSettings{resolution=SingrayG2RgbResolution.R1280x720});
                api.CameraFrameArrived+=Frame;
                api.StartRgbd();
            }
            catch(Exception){Stop();Status="RGBD start failed";}
        }
        public void Stop()
        {
            generation++; Reject("Auto off");
            if(!Active)return;
            Active=false;
            if(api){api.CameraFrameArrived-=Frame; api.StopRgbd();}
        }
        void Frame(SingrayG2SensorStream stream,SingrayG2CameraFrame f)
        {
            float now=Time.realtimeSinceStartup;
            if(!Active||stream!=SingrayG2SensorStream.Rgb||work!=null||pending!=null||now<next||
                !(f.Timestamp>stamp)||double.IsInfinity(f.Timestamp))return;
            next=now+.18f;
            var t=f.Texture as Texture2D;
            if(!t||!t.isReadable||t.format!=TextureFormat.RGBA32||t.width!=1280||t.height!=720)
            {Status="Waiting for 720p RGBA";return;}
            int w=t.width,h=t.height;
            if(buffer==null){buffer=new byte[w*h*4];grayBuffer=new byte[w*h];}
            t.GetPixelData<byte>(0).CopyTo(buffer);
            var copy=buffer;var gray=grayBuffer;
            received=now;stamp=f.Timestamp;ticket=generation;
            work=Task.Run(()=>DecodeFrame(copy,w,h,gray));
        }
        static Scan DecodeFrame(byte[] rgba,int w,int h,byte[] gray)
        {
            // Unity texture rows start at the bottom. Pixel queries use the top-left origin.
            for(int y=0;y<h;y++)
            {
                int src=(h-1-y)*w*4;
                for(int x=0;x<w;x++,src+=4)
                    gray[y*w+x]=(byte)((77*rgba[src]+150*rgba[src+1]+29*rgba[src+2])>>8);
            }
            var source=new PlanarYUVLuminanceSource(gray,w,h,0,0,w,h,false);
            var matrix=new HybridBinarizer(source).BlackMatrix;
            if(matrix==null)return null;
            var detection=new ZXing.QrCode.Internal.Detector(matrix).detect();
            if(detection==null)return null;
            int n=detection.Bits.Width;
            var p=detection.Points;
            if(p==null||p.Length<3)return null;
            var bl=p[0];var tl=p[1];var tr=p[2];
            float a=3.5f,b=n-a,c=p.Length>3?b-3:b;
            float rx=p.Length>3?p[3].X:tr.X+bl.X-tl.X;
            float ry=p.Length>3?p[3].Y:tr.Y+bl.Y-tl.Y;
            PerspectiveTransform Warp(float x,float y)=>PerspectiveTransform.quadrilateralToQuadrilateral(
                a,a,b,a,c,c,a,b,tl.X,tl.Y,tr.X,tr.Y,x,y,bl.X,bl.Y);
            var warp=Warp(rx,ry);
            var decoder=new ZXing.QrCode.Internal.Decoder();
            var data=decoder.decode(detection.Bits,null);
            // Small codes may lack an alignment mark. Retry bounded changes to the
            // projected fourth point. Keep the same transform for decoding and depth.
            if(data==null && p.Length==3 && n<=33)
            {
                for(int ring=1;ring<=2 && data==null;ring++)
                for(int j=-ring;j<=ring && data==null;j++)
                for(int i=-ring;i<=ring && data==null;i++)
                {
                    if(Math.Max(Math.Abs(i),Math.Abs(j))!=ring)continue;
                    var candidate=Warp(rx+.04f*(i*(tr.X-tl.X)+j*(bl.X-tl.X)),
                                       ry+.04f*(i*(tr.Y-tl.Y)+j*(bl.Y-tl.Y)));
                    var bits=GridSampler.Instance.sampleGrid(matrix,n,n,candidate);
                    if(bits==null)continue;
                    data=decoder.decode(bits,null);
                    if(data!=null)warp=candidate;
                }
            }
            if(data==null||string.IsNullOrEmpty(data.Text))return null;
            var scan=new Scan{text=data.Text};
            bool mirrored=data.Other is ZXing.QrCode.Internal.QRCodeDecoderMetaData meta && meta.IsMirrored;
            float[] pixels=new float[50];
            for(int i=0;i<25;i++){pixels[i*2]=n*(.5f+(mirrored?V(i):U(i)));pixels[i*2+1]=n*(.5f+(mirrored?U(i):V(i)));}
            warp.transformPoints(pixels);
            for(int i=0;i<50;i+=2)
                if(!(pixels[i]>=0 && pixels[i]<w && pixels[i+1]>=0 && pixels[i+1]<h))return scan;
            if(Math.Min(ResultPoint.distance(tl,tr),ResultPoint.distance(tl,bl))<52)return scan;
            scan.pixels=pixels;
            return scan;
        }
        static float U(int i)=>(i%5-2)*.18f;
        static float V(int i)=>(i/5-2)*.18f;
        static bool Good(Vector3 v)=>v.sqrMagnitude>1e-10f && v.sqrMagnitude<1e8f;
        // Fit P(u,v) = center + u * right + v * down, with coordinates in QR side units.
        public static bool Fit(Vector3[] points,out Estimate pose)
        {
            pose=default;
            if(points==null||points.Length!=25)return false;
            float limit=.012f;
            int best=0, mask=0;
            for(int i=0;i<25;i++)
            {
                if(!Good(points[i]))continue;
                for(int j=i+1;j<25;j++)
                {
                    if(j/5!=i/5||j-i<2||!Good(points[j]))continue;
                    for(int k=i+10;k<25;k+=5)
                    {
                        if(!Good(points[k]))continue;
                        var r=(points[j]-points[i])/(U(j)-U(i));
                        var d=(points[k]-points[i])/(V(k)-V(i));
                        var center=points[i]-r*U(i)-d*V(i);
                        int count=0,bits=0;
                        for(int l=0;l<25;l++)
                            if(Good(points[l])&&(points[l]-center-r*U(l)-d*V(l)).sqrMagnitude<limit*limit)
                            {count++;bits|=1<<l;}
                        if(count>best){best=count;mask=bits;}
                    }
                }
            }
            if(best<16)return false;
            float u=0,v=0,uu=0,uv=0,vv=0;
            Vector3 sum=default,pu=default,pv=default;
            int quadrants=0;
            for(int i=0;i<25;i++)if((mask&(1<<i))!=0)
            {
                u+=U(i);v+=V(i);sum+=points[i];
                if(U(i)*V(i)!=0)quadrants|=1<<((U(i)>0?1:0)+(V(i)>0?2:0));
            }
            if(quadrants!=15)return false;
            u/=best;v/=best;sum/=best;
            for(int i=0;i<25;i++)if((mask&(1<<i))!=0)
            {
                float x=U(i)-u,y=V(i)-v;
                uu+=x*x;uv+=x*y;vv+=y*y;pu+=(points[i]-sum)*x;pv+=(points[i]-sum)*y;
            }
            float det=uu*vv-uv*uv;
            if(!(det>.01f))return false;
            var right=(pu*vv-pv*uv)/det;var down=(pv*uu-pu*uv)/det;
            float width=(right.magnitude+down.magnitude)*.5f;
            if(!(width>=.045f&&width<=.8f)||Math.Abs(right.magnitude-down.magnitude)>.15f*width ||
               Math.Abs(Vector3.Dot(right.normalized,down.normalized))>.15f)return false;
            var origin=sum-right*u-down*v;
            float error=0;
            for(int i=0;i<25;i++)if((mask&(1<<i))!=0)
                error+=(points[i]-origin-right*U(i)-down*V(i)).sqrMagnitude;
            float rms=Mathf.Sqrt(error/best);
            if(!(rms<=Mathf.Min(.009f,width*.065f)))return false;
            pose=new Estimate{Center=origin,Rotation=Quaternion.LookRotation(Vector3.Cross(right,-down),-down),
                Width=width,Residual=rms,Inliers=best};
            return true;
        }
        void Reject(string reason,bool keepText=false)
        {
            pending=null;
            Valid=hasPrevious=false;
            Pose=default;
            previousText=null;
            if(!keepText)Text=null;
            Status=reason;
        }
        static bool Consistent(Estimate a,Estimate b)
        {
            return Vector3.Distance(a.Center,b.Center)<Mathf.Clamp(b.Width*.15f,.009f,.025f) &&
                Quaternion.Angle(a.Rotation,b.Rotation)<12 &&
                Mathf.Abs(a.Width-b.Width)<b.Width*.10f;
        }
        // Compare raw observations before smoothing. Never blend across an identity or pose jump.
        void Accept(string text,Estimate current,float time)
        {
            var raw=current;
            bool same=hasPrevious && text==previousText && time>lastGood &&
                time-lastGood<=.55f && Consistent(current,previous);
            bool tracked=same && Valid && Consistent(current,Pose);
            Text=text;
            if(same && (!Valid||tracked))
            {
                Estimate from=tracked?Pose:previous;
                float gain=tracked?Mathf.Clamp(1-Mathf.Exp(-(time-lastGood)/.36f),.3f,.8f):.5f;
                current.Center=Vector3.Lerp(from.Center,current.Center,gain);
                current.Rotation=Quaternion.Slerp(from.Rotation,current.Rotation,gain);
                current.Width=Mathf.Lerp(from.Width,current.Width,gain);
                Pose=current; Valid=true;
                Status="Auto ~"+(100*Pose.Width).ToString("F1")+" cm  "+Pose.Inliers+"/25";
            }
            else
            {
                Valid=false;Pose=default;Status="Hold still / checking";
            }
            previous=raw;previousText=text;hasPrevious=true;lastGood=time;
        }
        void BeginGrid(Scan scan)
        {
            if(scan==null){Reject("Searching");return;}
            if(Text!=scan.text)Reject("Reading depth");
            Text=scan.text;
            if(scan.pixels==null){Reject("Read only / move closer",true);return;}
            pending=scan;cursor=hits=0;
        }
        void SampleGrid(float now)
        {
            if(pending==null)return;
            if(now-received>.45f){Reject("Frame expired");return;}
            int end=Math.Min(25,cursor+5);
            long begin=System.Diagnostics.Stopwatch.GetTimestamp();
            while(cursor<end)
            {
                // Center first, then span the grid in a permuted order. All points use one RGB timestamp.
                int i=(12+cursor*7)%25;
                var pixel=new API.Vector2F{x=pending.pixels[i*2],y=pending.pixels[i*2+1]};
                API.Vector3F point=default;
                var pos=XvRgbdNative.Query(ref point,ref pixel,stamp,30)?
                    new Vector3(point.x,-point.y,point.z):Vector3.zero;
                samples[i]=pos;cursor++;
                if(Good(pos))hits++;
                if(hits+25-cursor<16){Reject("Read only / low depth",true);return;}
                if(System.Diagnostics.Stopwatch.GetTimestamp()-begin>=System.Diagnostics.Stopwatch.Frequency/500)break;
            }
            if(cursor<25)return;
            var scan=pending;pending=null;
            if(!Fit(samples,out var current)){Reject("Read only / uneven depth",true);return;}
            Accept(scan.text,current,received);
        }
        public void Tick()
        {
            float now=Time.realtimeSinceStartup;
            if(hasPrevious && now-lastGood>.55f)
            {
                Valid=hasPrevious=false;Pose=default;
                if(pending==null){Text=null;Status="Searching";}
                else Status="Reading depth";
            }
            if(work!=null && work.IsCompleted)
            {
                var done=work;work=null;
                if(done.IsFaulted)_=done.Exception;
                if(!Active||generation!=ticket)return;
                if(done.IsFaulted||done.IsCanceled){Reject("Decode failed");return;}
                if(now-received>.4f){Reject("Frame expired");return;}
                BeginGrid(done.Result);
            }
            if(!Active)return;
            if(now-Mathf.Max(started,received)>4)
            {
                Stop();Status="RGB timeout / tap to retry";return;
            }
            try {SampleGrid(now);}
            catch(Exception ex)
            {
                Stop();Status="Depth error / tap to retry";
                Debug.LogWarning("[G2-SPACE] Depth unavailable: "+ex.GetType().Name);
            }
        }
    }
}
