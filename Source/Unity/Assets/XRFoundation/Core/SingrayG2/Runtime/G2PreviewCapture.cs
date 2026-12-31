using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

namespace Singray.G2
{
    /// <summary>Main-thread JPEG export and bounded, silent Motion JPEG recording.</summary>
    public sealed class G2PreviewCapture : IDisposable
    {
        private BinaryWriter writer;
        private Texture2D pixels;
        private string target;
        private int width, height;
        private readonly List<int> lengths = new List<int>();
        private double start, last;
        public bool Recording => writer != null;
        public int Frames => lengths.Count;
        public string LastFile { get; private set; }

        private static string Destination(string extension)
        {
            #if UNITY_EDITOR
            var folder = Path.Combine(Application.dataPath,"..","G2Captures");
#else
            var folder = Path.Combine(Application.persistentDataPath,"G2Captures");
#endif
            Directory.CreateDirectory(folder);
            return Path.Combine(folder,DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6)+extension);
        }

        /// <summary>Rotate saved frames without modifying the source texture.</summary>
        public bool Rotate180 { get; set; }

        private byte[] Read(Texture source,Texture2D buffer)
        {
            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(buffer.width,buffer.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            try
            {
                if (Rotate180) Graphics.Blit(source,rt,-Vector2.one,Vector2.one);
                else Graphics.Blit(source,rt);
                RenderTexture.active = rt;
                buffer.ReadPixels(new Rect(0,0,buffer.width,buffer.height),0,0,false);
                return ImageConversion.EncodeToJPG(buffer,85);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static void Free(Texture2D t)
        {
            if (!t) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(t);
            else UnityEngine.Object.DestroyImmediate(t);
        }
        public string Photo(Texture source)
        {
            if (!source) throw new ArgumentNullException(nameof(source));
            var path = Destination(".jpg");
            var buffer = new Texture2D(source.width,source.height,TextureFormat.RGB24,false);
            try
            {
                File.WriteAllBytes(path+".part",Read(source,buffer));
                File.Move(path+".part",path);
                return LastFile = path;
            }
            finally { Free(buffer); File.Delete(path+".part"); }
        }

        public void Begin(Texture source)
        {
            if (Recording) throw new InvalidOperationException("Already recording");
            if (!source) throw new ArgumentNullException(nameof(source));
            target = Destination(".avi");
            lengths.Clear();
            float scale = Mathf.Min(1f,640f/source.width,480f/source.height);
            width = Math.Max(2,Mathf.RoundToInt(source.width*scale/2)*2);
            height = Math.Max(2,Mathf.RoundToInt(source.height*scale/2)*2);
            try
            {
                pixels = new Texture2D(width,height,TextureFormat.RGB24,false);
                writer = new BinaryWriter(new FileStream(target+".part",FileMode.CreateNew,FileAccess.Write,FileShare.None));
                writer.Write(new byte[224]);
                start = Time.realtimeSinceStartupAsDouble;
                last = start-1;
                Push(source);
            }
            catch { Abort(); throw; }
        }

        public void Push(Texture source)
        {
            if (!Recording) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now-start>=30 || Frames>=300 || writer.BaseStream.Position>=64000000) { End(); return; }
            if (now-last < 0.1) return;
            try
            {
                var jpg = Read(source,pixels);
                Four("00dc"); writer.Write(jpg.Length); writer.Write(jpg);
                if ((jpg.Length&1)!=0) writer.Write((byte)0);
                lengths.Add(jpg.Length);
                last = now;
            }
            catch { Abort(); throw; }
        }

        private void Four(string s) => writer.Write(Encoding.ASCII.GetBytes(s));
        private void Words(params int[] values) { foreach(int v in values) writer.Write(v); }
        public string End()
        {
            if (!Recording) return null;
            try
            {
                int end = checked((int)writer.BaseStream.Position);
                int interval = Frames<2 ? 100000 : Math.Max(100000,(int)Math.Round(1000000*(last-start)/(Frames-1)));
                int size = width*height*3;
                Four("idx1"); Words(16*Frames);
                int offset=4;
                foreach (int n in lengths)
                {
                    Four("00dc"); Words(16,offset,n);
                    offset+=8+n+(n&1);
                }
                int total = (int)writer.BaseStream.Position;
                writer.BaseStream.Position = 0;
                Four("RIFF"); Words(total-8); Four("AVI ");
                Four("LIST"); Words(192); Four("hdrl");
                Four("avih"); Words(56,interval,size*10,0,16,Frames,0,1,size,width,height,0,0,0,0);
                Four("LIST"); Words(116); Four("strl");
                Four("strh"); Words(56); Four("vids"); Four("MJPG");
                Words(0,0,0,interval,1000000,0,Frames,size,-1,0,0,width|(height<<16));
                Four("strf"); Words(40,40,width,height,1|(24<<16)); Four("MJPG"); Words(size,0,0,0,0);
                Four("LIST"); Words(end-220); Four("movi");
                if (writer.BaseStream.Position!=224) throw new InvalidDataException("AVI header");
                writer.Dispose(); writer=null;
                File.Move(target+".part",target);
                return LastFile=target;
            }
            finally { Abort(); }
        }

        private void Abort()
        {
            var active=writer;
            writer=null;
            Free(pixels); pixels=null;
            try { active?.Dispose(); }
            finally { if (target!=null) File.Delete(target+".part"); }
        }
        public void Dispose() => End();
    }
}

