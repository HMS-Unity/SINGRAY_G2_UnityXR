using System;
using Singray.Foundation;
using UnityEngine;

namespace Singray.G2
{
    /// <summary>One independently owned G2 fisheye reader. Use only on the Unity main thread.</summary>
    public sealed class G2FisheyeChannel : IDisposable
    {
        public enum ReaderState { Stopped, Starting, Live, Interrupted, Unavailable, TimedOut, Faulted }
        private readonly XvStereoCamera reader;
        private float lastFrame;
        private bool disposed;
        private bool fresh;
        public int Index { get; }
        public ReaderState State { get; private set; }
        public bool IsOpen => reader.IsOpen;
        /// <summary>Borrowed until Stop, a size change or an interruption. Do not destroy.</summary>
        public Texture Texture { get; private set; }
        public double Timestamp { get; private set; }

        public G2FisheyeChannel(int index)
        {
            if (index < 0 || index > 3) throw new ArgumentOutOfRangeException(nameof(index));
            Index = index;
            reader = new XvStereoCamera(new XvStereoCameraParameter { cameraIndex = (StereoCameraIndex)index }, Receive);
        }

        /// <summary>True means a reader was opened. Call Poll to wait for the first frame.</summary>
        public bool Start()
        {
            if (disposed) throw new ObjectDisposedException(nameof(G2FisheyeChannel));
            if (IsOpen) return true;
            State = ReaderState.Starting;
            lastFrame = Time.realtimeSinceStartup;
            try { reader.StartCapture(); }
            catch (Exception e) { Fail(e); return false; }
            if (!IsOpen) Finish(ReaderState.Unavailable);
            return IsOpen;
        }

        /// <summary>Call once per Update. True only on a new, timestamped frame.</summary>
        public bool Poll()
        {
            if (!IsOpen) return false;
            fresh = false;
            float age = Time.realtimeSinceStartup - lastFrame;
            if (age >= 10f) { Finish(ReaderState.TimedOut); return false; }
            try { reader.Update(); }
            catch (Exception e) { Fail(e); return false; }
            if (!IsOpen) { Finish(ReaderState.Unavailable); return false; }
            if (!fresh && State == ReaderState.Live && (age >= 1.5f || !Texture))
            {
                State = ReaderState.Interrupted;
                Texture = null;
            }
            return fresh;
        }

        private void Receive(cameraData data)
        {
            if (!IsOpen || data == null || !data.tex || data.parameter.timeStamp <= Timestamp) return;
            Texture = data.tex;
            Timestamp = data.parameter.timeStamp;
            lastFrame = Time.realtimeSinceStartup;
            State = ReaderState.Live;
            fresh = true;
        }

        private void Fail(Exception e)
        {
            Finish(ReaderState.Faulted);
            Debug.LogException(e);
        }

        private void Finish(ReaderState result)
        {
            State = result;
            Texture = null;
            Timestamp = 0;
            fresh = false;
            reader.StopCapture();
        }

        public void Stop() => Finish(ReaderState.Stopped);
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stop();
        }
    }
}
